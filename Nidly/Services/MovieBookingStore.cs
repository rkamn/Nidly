using System.Data;
using System.Security.Cryptography;
using MySqlConnector;
using Nidly.Models;

namespace Nidly.Services
{
    public sealed class MovieBookingStore(string connectionString)
    {
        private static readonly string[] SeatNumbers = Enumerable
            .Range('A', 4)
            .SelectMany(row => Enumerable.Range(1, 10).Select(number => $"{(char)row}{number}"))
            .ToArray();

        public async Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            await using var connection = new MySqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);

            var schemaStatements = new[]
            {
                """
                CREATE TABLE IF NOT EXISTS `Showtimes` (
                    `Id` INT NOT NULL AUTO_INCREMENT,
                    `MovieId` INT NOT NULL,
                    `StartsAtUtc` DATETIME(6) NOT NULL,
                    `ScreenName` VARCHAR(80) NOT NULL,
                    `Format` VARCHAR(2) NOT NULL DEFAULT '2D',
                    PRIMARY KEY (`Id`),
                    UNIQUE KEY `UQ_Showtimes_Movie_Time_Screen` (`MovieId`, `StartsAtUtc`, `ScreenName`),
                    CONSTRAINT `FK_Showtimes_Movies` FOREIGN KEY (`MovieId`) REFERENCES `Movies` (`Id`)
                ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4
                """,
                """
                CREATE TABLE IF NOT EXISTS `TicketPaymentDetails` (
                    `BookingId` INT NOT NULL,
                    `ShowtimeId` INT NOT NULL,
                    `RazorpayOrderId` VARCHAR(64) NULL,
                    `RazorpayPaymentId` VARCHAR(64) NULL,
                    `TicketCode` CHAR(32) NOT NULL,
                    `TicketNumber` INT UNSIGNED NOT NULL,
                    `Status` VARCHAR(16) NOT NULL,
                    `HoldExpiresAtUtc` DATETIME(6) NOT NULL,
                    `PaidAtUtc` DATETIME(6) NULL,
                    PRIMARY KEY (`BookingId`),
                    UNIQUE KEY `UQ_TicketPaymentDetails_Order` (`RazorpayOrderId`),
                    UNIQUE KEY `UQ_TicketPaymentDetails_Payment` (`RazorpayPaymentId`),
                    UNIQUE KEY `UQ_TicketPaymentDetails_TicketCode` (`TicketCode`),
                    UNIQUE KEY `UQ_TicketPaymentDetails_TicketNumber` (`TicketNumber`),
                    CONSTRAINT `FK_TicketPaymentDetails_Bookings` FOREIGN KEY (`BookingId`) REFERENCES `TicketBookings` (`Id`),
                    CONSTRAINT `FK_TicketPaymentDetails_Showtimes` FOREIGN KEY (`ShowtimeId`) REFERENCES `Showtimes` (`Id`)
                ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4
                """,
                """
                CREATE TABLE IF NOT EXISTS `ShowtimeSeats` (
                    `ShowtimeId` INT NOT NULL,
                    `SeatNumber` VARCHAR(8) NOT NULL,
                    `BookingId` INT NULL,
                    `Status` VARCHAR(16) NOT NULL DEFAULT 'Available',
                    `HoldExpiresAtUtc` DATETIME(6) NULL,
                    PRIMARY KEY (`ShowtimeId`, `SeatNumber`),
                    KEY `IX_ShowtimeSeats_Booking` (`BookingId`),
                    CONSTRAINT `FK_ShowtimeSeats_Showtimes` FOREIGN KEY (`ShowtimeId`) REFERENCES `Showtimes` (`Id`),
                    CONSTRAINT `FK_ShowtimeSeats_Bookings` FOREIGN KEY (`BookingId`) REFERENCES `TicketBookings` (`Id`)
                ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4
                """
            };

            foreach (var statement in schemaStatements)
            {
                await using var command = new MySqlCommand(statement, connection);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await EnsureTicketNumberSchemaAsync(connection, cancellationToken);
            await EnsureShowtimeFormatSchemaAsync(connection, cancellationToken);
            await RenameShowtimeScreenAsync(connection, cancellationToken);
            await SeedShowtimesAsync(connection, cancellationToken);
        }

        public async Task<IReadOnlyList<Showtime>> GetShowtimesAsync(
            int? movieId = null,
            CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            var sql = """
                SELECT s.`Id`, s.`MovieId`, m.`Name` AS `MovieName`,
                       s.`StartsAtUtc`, s.`ScreenName`, s.`Format`
                FROM `Showtimes` s
                INNER JOIN `Movies` m ON m.`Id` = s.`MovieId`
                WHERE s.`StartsAtUtc` > UTC_TIMESTAMP()
                """;
            if (movieId.HasValue)
            {
                sql += " AND s.`MovieId` = @movieId";
            }

            sql += " ORDER BY s.`StartsAtUtc`, m.`Name`";
            await using var command = new MySqlCommand(sql, connection);
            if (movieId.HasValue)
            {
                command.Parameters.AddWithValue("@movieId", movieId.Value);
            }

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var showtimes = new List<Showtime>();
            while (await reader.ReadAsync(cancellationToken))
            {
                showtimes.Add(ReadShowtime(reader));
            }

            return showtimes;
        }

        public async Task<bool> CreateShowtimeAsync(
            int movieId,
            DateTime startsAtUtc,
            string screenName,
            string format,
            int rows,
            int seatsPerRow,
            CancellationToken cancellationToken = default)
        {
            if (format is not ("2D" or "3D") || rows is < 1 or > 20 || seatsPerRow is < 1 or > 30)
            {
                throw new ArgumentOutOfRangeException(nameof(format), "The showtime or auditorium layout is invalid.");
            }

            var seats = Enumerable.Range(0, rows)
                .SelectMany(row => Enumerable.Range(1, seatsPerRow)
                    .Select(number => $"{(char)('A' + row)}{number}"))
                .ToArray();
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var checkRoomAndMovie = new MySqlCommand(
                """
                SELECT
                    EXISTS(SELECT 1 FROM `Movies` WHERE `Id` = @movieId) AS `MovieExists`,
                    EXISTS(SELECT 1 FROM `Auditoriums` WHERE `Name` = @screenName AND `IsActive` = TRUE) AS `AuditoriumExists`,
                    EXISTS(SELECT 1 FROM `Showtimes`
                           WHERE `ScreenName` = @screenName AND `StartsAtUtc` = @startsAtUtc) AS `TimeTaken`
                """,
                connection,
                transaction))
            {
                checkRoomAndMovie.Parameters.AddWithValue("@movieId", movieId);
                checkRoomAndMovie.Parameters.AddWithValue("@screenName", screenName);
                checkRoomAndMovie.Parameters.AddWithValue("@startsAtUtc", startsAtUtc);
                await using var reader = await checkRoomAndMovie.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken)
                    || !reader.GetBoolean("MovieExists")
                    || !reader.GetBoolean("AuditoriumExists")
                    || reader.GetBoolean("TimeTaken"))
                {
                    return false;
                }
            }

            await using var insertShowtime = new MySqlCommand(
                """
                INSERT INTO `Showtimes` (`MovieId`, `StartsAtUtc`, `ScreenName`, `Format`)
                VALUES (@movieId, @startsAtUtc, @screenName, @format)
                """,
                connection,
                transaction);
            insertShowtime.Parameters.AddWithValue("@movieId", movieId);
            insertShowtime.Parameters.AddWithValue("@startsAtUtc", startsAtUtc);
            insertShowtime.Parameters.AddWithValue("@screenName", screenName);
            insertShowtime.Parameters.AddWithValue("@format", format);
            await insertShowtime.ExecuteNonQueryAsync(cancellationToken);
            var showtimeId = checked((int)insertShowtime.LastInsertedId);

            var seatParameters = seats.Select((_, index) => $"(@showtimeId, @seat{index})");
            await using var insertSeats = new MySqlCommand(
                $"INSERT INTO `ShowtimeSeats` (`ShowtimeId`, `SeatNumber`) VALUES {string.Join(", ", seatParameters)}",
                connection,
                transaction);
            insertSeats.Parameters.AddWithValue("@showtimeId", showtimeId);
            for (var index = 0; index < seats.Length; index++)
            {
                insertSeats.Parameters.AddWithValue($"@seat{index}", seats[index]);
            }
            await insertSeats.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }

        public async Task<bool> UpdateShowtimeFormatAsync(
            int showtimeId,
            string format,
            CancellationToken cancellationToken = default)
        {
            if (format is not ("2D" or "3D"))
            {
                throw new ArgumentOutOfRangeException(nameof(format), "Showtime format must be 2D or 3D.");
            }

            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);
            string currentFormat;
            await using (var findShowtime = new MySqlCommand(
                """
                SELECT `Format`
                FROM `Showtimes`
                WHERE `Id` = @showtimeId AND `StartsAtUtc` > UTC_TIMESTAMP()
                FOR UPDATE
                """,
                connection,
                transaction))
            {
                findShowtime.Parameters.AddWithValue("@showtimeId", showtimeId);
                var result = await findShowtime.ExecuteScalarAsync(cancellationToken);
                if (result is null)
                {
                    return false;
                }

                currentFormat = Convert.ToString(result)
                    ?? throw new InvalidOperationException("The showtime format was missing.");
            }

            if (string.Equals(currentFormat, format, StringComparison.Ordinal))
            {
                await transaction.CommitAsync(cancellationToken);
                return true;
            }

            await using (var checkBookings = new MySqlCommand(
                """
                SELECT EXISTS(
                    SELECT 1
                    FROM `TicketPaymentDetails`
                    WHERE `ShowtimeId` = @showtimeId
                      AND `Status` IN ('Pending', 'Paid', 'Free', 'CounterCash', 'CounterOnline')
                )
                """,
                connection,
                transaction))
            {
                checkBookings.Parameters.AddWithValue("@showtimeId", showtimeId);
                if (Convert.ToInt32(await checkBookings.ExecuteScalarAsync(cancellationToken)) != 0)
                {
                    return false;
                }
            }

            await using var updateShowtime = new MySqlCommand(
                "UPDATE `Showtimes` SET `Format` = @format WHERE `Id` = @showtimeId",
                connection,
                transaction);
            updateShowtime.Parameters.AddWithValue("@format", format);
            updateShowtime.Parameters.AddWithValue("@showtimeId", showtimeId);
            if (await updateShowtime.ExecuteNonQueryAsync(cancellationToken) != 1)
            {
                return false;
            }

            await transaction.CommitAsync(cancellationToken);
            return true;
        }

        public async Task<IReadOnlyList<ShowtimeSeat>> GetSeatStatusesAsync(
            int showtimeId,
            CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using (var releaseExpired = new MySqlCommand(
                """
                UPDATE `ShowtimeSeats`
                SET `Status` = 'Available', `BookingId` = NULL, `HoldExpiresAtUtc` = NULL
                WHERE `ShowtimeId` = @showtimeId
                  AND `Status` = 'Held'
                  AND `HoldExpiresAtUtc` <= UTC_TIMESTAMP()
                """,
                connection))
            {
                releaseExpired.Parameters.AddWithValue("@showtimeId", showtimeId);
                await releaseExpired.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var command = new MySqlCommand(
                """
                SELECT `SeatNumber`, `Status`
                FROM `ShowtimeSeats`
                WHERE `ShowtimeId` = @showtimeId
                ORDER BY LEFT(`SeatNumber`, 1), CAST(SUBSTRING(`SeatNumber`, 2) AS UNSIGNED)
                """,
                connection);
            command.Parameters.AddWithValue("@showtimeId", showtimeId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            var seats = new List<ShowtimeSeat>();
            while (await reader.ReadAsync(cancellationToken))
            {
                var state = reader.GetString("Status") switch
                {
                    "Available" => ShowtimeSeatState.Available,
                    "Held" => ShowtimeSeatState.Held,
                    "Sold" => ShowtimeSeatState.Booked,
                    var status => throw new InvalidOperationException(
                        $"Showtime seat has an unexpected status: {status}.")
                };
                seats.Add(new ShowtimeSeat(reader.GetString("SeatNumber"), state));
            }

            return seats;
        }

        public async Task<BookingCreationResult> CreatePendingBookingAsync(
            int movieId,
            int? customerId,
            string customerName,
            string customerMobileNumber,
            int showtimeId,
            IReadOnlyList<string>? requestedSeats,
            string? couponCode,
            CancellationToken cancellationToken = default,
            string? counterPaymentMethod = null,
            int? createdByAccountId = null)
        {
            if (requestedSeats is null || requestedSeats.Any(string.IsNullOrWhiteSpace))
            {
                return new BookingCreationResult(
                    null,
                    "SeatNumbers",
                    "Select one seat per person.");
            }

            var seats = requestedSeats
                .Select(seat => seat.Trim().ToUpperInvariant())
                .ToArray();
            if (seats.Length is < 1 or > 40
                || seats.Distinct(StringComparer.Ordinal).Count() != seats.Length)
            {
                return new BookingCreationResult(
                    null,
                    "SeatNumbers",
                    "Select between 1 and 40 distinct seats from the available seat map.");
            }

            if (counterPaymentMethod is not null
                && counterPaymentMethod is not ("CounterCash" or "CounterOnline"))
            {
                return new BookingCreationResult(
                    null,
                    "CounterPaymentMethod",
                    "Choose cash or online payment for this counter sale.");
            }

            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

            var showtime = await FindShowtimeAsync(connection, transaction, showtimeId, cancellationToken);
            if (showtime is null || showtime.MovieId != movieId)
            {
                return new BookingCreationResult(null, "ShowtimeId", "Choose a valid showtime for this movie.");
            }

            var auditoriumSeats = new HashSet<string>(StringComparer.Ordinal);
            await using (var findSeats = new MySqlCommand(
                "SELECT `SeatNumber` FROM `ShowtimeSeats` WHERE `ShowtimeId` = @showtimeId",
                connection,
                transaction))
            {
                findSeats.Parameters.AddWithValue("@showtimeId", showtimeId);
                await using var reader = await findSeats.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    auditoriumSeats.Add(reader.GetString("SeatNumber"));
                }
            }
            if (seats.Any(seat => !auditoriumSeats.Contains(seat)))
            {
                return new BookingCreationResult(
                    null,
                    "SeatNumbers",
                    "Choose seats from the selected show's auditorium.");
            }

            if (string.IsNullOrWhiteSpace(customerMobileNumber))
            {
                return new BookingCreationResult(null, "MobileNumber", "Enter a mobile number.");
            }

            customerName = string.IsNullOrWhiteSpace(customerName) ? "Guest" : customerName.Trim();
            customerMobileNumber = customerMobileNumber.Trim();
            if (customerId.HasValue)
            {
                var customer = await FindCustomerAsync(connection, transaction, customerId.Value, cancellationToken);
                if (customer is null || customer.MobileNumber != customerMobileNumber)
                {
                    return new BookingCreationResult(
                        null,
                        "MobileNumber",
                        "The customer profile changed while booking. Please check the mobile number and try again.");
                }

                customerName = customer.Name;
            }

            var normalizedCouponCode = couponCode?.Trim().ToUpperInvariant();
            Coupon? coupon = null;
            if (!string.IsNullOrEmpty(normalizedCouponCode))
            {
                coupon = await FindCouponAsync(connection, transaction, normalizedCouponCode, cancellationToken);
                if (coupon is null || !coupon.IsActive)
                {
                    return new BookingCreationResult(
                        null,
                        "CouponCode",
                        "That coupon code isn't recognized or is inactive.");
                }

                if (BookingPolicy.TodayInIndia > coupon.ValidThrough)
                {
                    return new BookingCreationResult(
                        null,
                        "CouponCode",
                        $"{coupon.Code} expired after {coupon.ValidThrough:MMMM d, yyyy}.");
                }
            }

            var subtotal = BookingPolicy.TicketPriceInr * seats.Length;
            var discount = coupon is null
                ? 0m
                : Math.Round(subtotal * coupon.DiscountPercent / 100m, 2, MidpointRounding.AwayFromZero);
            var now = DateTime.UtcNow;
            var total = subtotal - discount;
            var isFreeBooking = total == 0m;
            var isCounterSale = counterPaymentMethod is not null;
            var isCompletedAtCreation = isFreeBooking || isCounterSale;
            var holdExpiresAtUtc = isCompletedAtCreation
                ? now
                : now.AddMinutes(BookingPolicy.SeatHoldMinutes);
            await ReleaseExpiredSeatsAsync(connection, transaction, showtimeId, now, cancellationToken);

            var movie = await FindMovieAsync(connection, transaction, movieId, cancellationToken);
            if (movie is null)
            {
                return new BookingCreationResult(null, "MovieId", "Choose an available movie.");
            }

            await using var insertBooking = new MySqlCommand(
                """
                INSERT INTO `TicketBookings`
                    (`MovieId`, `CustomerId`, `CustomerNameSnapshot`, `CustomerMobileNumberSnapshot`,
                     `TicketCount`, `TicketPrice`, `Subtotal`, `Discount`, `Total`, `CouponCode`, `CreatedAtUtc`)
                VALUES
                    (@movieId, @customerId, @customerName, @customerMobileNumber,
                     @ticketCount, @ticketPrice, @subtotal, @discount, @total, @couponCode, @createdAtUtc)
                """,
                connection,
                transaction);
            insertBooking.Parameters.AddWithValue("@movieId", movieId);
            insertBooking.Parameters.AddWithValue(
                "@customerId",
                customerId.HasValue ? customerId.Value : DBNull.Value);
            insertBooking.Parameters.AddWithValue("@customerName", customerName);
            insertBooking.Parameters.AddWithValue("@customerMobileNumber", customerMobileNumber);
            insertBooking.Parameters.AddWithValue("@ticketCount", seats.Length);
            insertBooking.Parameters.AddWithValue("@ticketPrice", BookingPolicy.TicketPriceInr);
            insertBooking.Parameters.AddWithValue("@subtotal", subtotal);
            insertBooking.Parameters.AddWithValue("@discount", discount);
            insertBooking.Parameters.AddWithValue("@total", subtotal - discount);
            insertBooking.Parameters.AddWithValue("@couponCode", coupon is null ? DBNull.Value : coupon.Code);
            insertBooking.Parameters.AddWithValue("@createdAtUtc", now);
            await insertBooking.ExecuteNonQueryAsync(cancellationToken);
            var bookingId = checked((int)insertBooking.LastInsertedId);
            var ticketCode = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var ticketNumber = await GenerateTicketNumberAsync(connection, transaction, cancellationToken);

            await using var insertPaymentDetails = new MySqlCommand(
                """
                INSERT INTO `TicketPaymentDetails`
                    (`BookingId`, `ShowtimeId`, `TicketCode`, `TicketNumber`, `Status`, `HoldExpiresAtUtc`,
                     `PaidAtUtc`, `PaymentMethod`, `CreatedByAccountId`)
                VALUES
                    (@bookingId, @showtimeId, @ticketCode, @ticketNumber, @status, @expiresAtUtc,
                     @paidAtUtc, @paymentMethod, @createdBy)
                """,
                connection,
                transaction);
            insertPaymentDetails.Parameters.AddWithValue("@bookingId", bookingId);
            insertPaymentDetails.Parameters.AddWithValue("@showtimeId", showtimeId);
            insertPaymentDetails.Parameters.AddWithValue("@ticketCode", ticketCode);
            insertPaymentDetails.Parameters.AddWithValue("@ticketNumber", ticketNumber);
            insertPaymentDetails.Parameters.AddWithValue("@status", isFreeBooking
                ? "Free"
                : isCounterSale ? counterPaymentMethod! : "Pending");
            insertPaymentDetails.Parameters.AddWithValue("@expiresAtUtc", holdExpiresAtUtc);
            insertPaymentDetails.Parameters.AddWithValue(
                "@paidAtUtc",
                isCompletedAtCreation ? now : DBNull.Value);
            insertPaymentDetails.Parameters.AddWithValue(
                "@paymentMethod",
                counterPaymentMethod ?? (isFreeBooking ? "Free" : "Razorpay"));
            insertPaymentDetails.Parameters.AddWithValue(
                "@createdBy",
                createdByAccountId.HasValue ? createdByAccountId.Value : DBNull.Value);
            await insertPaymentDetails.ExecuteNonQueryAsync(cancellationToken);

            foreach (var seat in seats)
            {
                await using var holdSeat = new MySqlCommand(
                    """
                    UPDATE `ShowtimeSeats`
                    SET `Status` = @status, `BookingId` = @bookingId, `HoldExpiresAtUtc` = @seatHoldExpiresAtUtc
                    WHERE `ShowtimeId` = @showtimeId
                      AND `SeatNumber` = @seat
                      AND `Status` = 'Available'
                    """,
                    connection,
                    transaction);
                holdSeat.Parameters.AddWithValue("@bookingId", bookingId);
                holdSeat.Parameters.AddWithValue("@status", isCompletedAtCreation ? "Sold" : "Held");
                holdSeat.Parameters.AddWithValue(
                    "@seatHoldExpiresAtUtc",
                    isCompletedAtCreation ? DBNull.Value : holdExpiresAtUtc);
                holdSeat.Parameters.AddWithValue("@showtimeId", showtimeId);
                holdSeat.Parameters.AddWithValue("@seat", seat);

                if (await holdSeat.ExecuteNonQueryAsync(cancellationToken) != 1)
                {
                    return new BookingCreationResult(
                        null,
                        "SeatNumbers",
                        $"Seat {seat} is no longer available. Please choose again.");
                }
            }

            if (isCompletedAtCreation)
            {
                await EnsureCustomerForCompletedBookingAsync(connection, transaction, bookingId, cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            var booking = new TicketBooking(
                Id: bookingId,
                MovieName: movie.Name,
                CustomerName: customerName,
                CustomerMobileNumber: customerMobileNumber,
                TicketCount: seats.Length,
                TicketPrice: BookingPolicy.TicketPriceInr,
                Subtotal: subtotal,
                Discount: discount,
                Total: total,
                CouponCode: coupon?.Code,
                CreatedAtUtc: now);

            return new BookingCreationResult(booking)
            {
                Showtime = showtime,
                SeatNumbers = seats.OrderBy(seat => seat, StringComparer.Ordinal).ToArray(),
                TicketCode = ticketCode,
                HoldExpiresAtUtc = holdExpiresAtUtc
            };
        }

        public async Task SetRazorpayOrderIdAsync(
            int bookingId,
            string orderId,
            CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                """
                UPDATE `TicketPaymentDetails`
                SET `RazorpayOrderId` = @orderId
                WHERE `BookingId` = @bookingId AND `Status` = 'Pending' AND `RazorpayOrderId` IS NULL
                """,
                connection);
            command.Parameters.AddWithValue("@orderId", orderId);
            command.Parameters.AddWithValue("@bookingId", bookingId);
            if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            {
                throw new InvalidOperationException("The pending booking could not be linked to its Razorpay order.");
            }
        }

        public async Task ReleasePendingBookingAsync(
            int bookingId,
            CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

            await using (var releaseSeats = new MySqlCommand(
                """
                UPDATE `ShowtimeSeats`
                SET `Status` = 'Available', `BookingId` = NULL, `HoldExpiresAtUtc` = NULL
                WHERE `BookingId` = @bookingId AND `Status` = 'Held'
                """,
                connection,
                transaction))
            {
                releaseSeats.Parameters.AddWithValue("@bookingId", bookingId);
                await releaseSeats.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var failPayment = new MySqlCommand(
                """
                UPDATE `TicketPaymentDetails`
                SET `Status` = 'Failed'
                WHERE `BookingId` = @bookingId AND `Status` = 'Pending'
                """,
                connection,
                transaction))
            {
                failPayment.Parameters.AddWithValue("@bookingId", bookingId);
                await failPayment.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        public async Task<TicketCheckout?> FindPendingCheckoutAsync(
            int bookingId,
            int? customerId = null,
            CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                """
                SELECT b.`Id`, m.`Name` AS `MovieName`,
                       COALESCE(b.`CustomerNameSnapshot`, c.`Name`) AS `CustomerName`,
                       COALESCE(b.`CustomerMobileNumberSnapshot`, c.`MobileNumber`) AS `CustomerMobileNumber`,
                       b.`TicketCount`, b.`TicketPrice`, b.`Subtotal`, b.`Discount`,
                       b.`Total`, b.`CouponCode`, b.`CreatedAtUtc`,
                       s.`Id` AS `ShowtimeId`, s.`MovieId`, s.`StartsAtUtc`, s.`ScreenName`, s.`Format`,
                       p.`TicketCode`, p.`RazorpayOrderId`, p.`HoldExpiresAtUtc`
                FROM `TicketBookings` b
                INNER JOIN `Movies` m ON m.`Id` = b.`MovieId`
                LEFT JOIN `Customers` c ON c.`Id` = b.`CustomerId`
                INNER JOIN `TicketPaymentDetails` p ON p.`BookingId` = b.`Id`
                INNER JOIN `Showtimes` s ON s.`Id` = p.`ShowtimeId`
                WHERE b.`Id` = @bookingId
                  AND p.`Status` = 'Pending'
                  AND p.`RazorpayOrderId` IS NOT NULL
                  AND p.`HoldExpiresAtUtc` > UTC_TIMESTAMP()
                  AND (@customerId IS NULL OR b.`CustomerId` = @customerId)
                """,
                connection);
            command.Parameters.AddWithValue("@bookingId", bookingId);
            command.Parameters.AddWithValue("@customerId", customerId.HasValue ? customerId.Value : DBNull.Value);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            var booking = ReadBooking(reader);
            var showtime = ReadShowtime(reader, "ShowtimeId");
            var ticketCode = reader.GetString("TicketCode");
            var orderId = reader.GetString("RazorpayOrderId");
            var holdExpiresAtUtc = AsUtc(reader.GetDateTime("HoldExpiresAtUtc"));
            await reader.CloseAsync();

            var seats = await GetBookingSeatsAsync(connection, bookingId, "Held", cancellationToken);
            return new TicketCheckout(booking, showtime, seats, ticketCode, orderId, holdExpiresAtUtc);
        }

        public async Task<PaymentCompletionResult> CompletePaymentAsync(
            int bookingId,
            string orderId,
            string paymentId,
            CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                """
                SELECT `RazorpayOrderId`, `RazorpayPaymentId`, `TicketCode`, `Status`, `HoldExpiresAtUtc`
                FROM `TicketPaymentDetails`
                WHERE `BookingId` = @bookingId
                FOR UPDATE
                """,
                connection,
                transaction);
            command.Parameters.AddWithValue("@bookingId", bookingId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            if (!await reader.ReadAsync(cancellationToken))
            {
                return new PaymentCompletionResult(null, "The booking could not be found.");
            }

            var savedOrderId = reader.IsDBNull(reader.GetOrdinal("RazorpayOrderId"))
                ? null
                : reader.GetString("RazorpayOrderId");
            var savedPaymentId = reader.IsDBNull(reader.GetOrdinal("RazorpayPaymentId"))
                ? null
                : reader.GetString("RazorpayPaymentId");
            var ticketCode = reader.GetString("TicketCode");
            var status = reader.GetString("Status");
            var holdExpiresAtUtc = AsUtc(reader.GetDateTime("HoldExpiresAtUtc"));
            await reader.CloseAsync();

            if (status == "Paid" && savedPaymentId == paymentId && savedOrderId == orderId)
            {
                return new PaymentCompletionResult(ticketCode, null);
            }

            if (status != "Pending" || savedOrderId != orderId)
            {
                return new PaymentCompletionResult(null, "This payment does not match an active booking.");
            }

            if (holdExpiresAtUtc <= DateTime.UtcNow)
            {
                await ExpireBookingAsync(connection, transaction, bookingId, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return new PaymentCompletionResult(null, "The seat hold expired before payment was confirmed.");
            }

            await EnsureCustomerForCompletedBookingAsync(connection, transaction, bookingId, cancellationToken);

            var ticketCount = await GetBookingTicketCountAsync(connection, transaction, bookingId, cancellationToken);
            await using (var sellSeats = new MySqlCommand(
                """
                UPDATE `ShowtimeSeats`
                SET `Status` = 'Sold', `HoldExpiresAtUtc` = NULL
                WHERE `BookingId` = @bookingId AND `Status` = 'Held'
                """,
                connection,
                transaction))
            {
                sellSeats.Parameters.AddWithValue("@bookingId", bookingId);
                if (await sellSeats.ExecuteNonQueryAsync(cancellationToken) != ticketCount)
                {
                    throw new InvalidOperationException("The held seat count does not match the ticket count.");
                }
            }

            await using (var markPaid = new MySqlCommand(
                """
                UPDATE `TicketPaymentDetails`
                SET `Status` = 'Paid', `RazorpayPaymentId` = @paymentId, `PaidAtUtc` = @paidAtUtc
                WHERE `BookingId` = @bookingId AND `Status` = 'Pending'
                """,
                connection,
                transaction))
            {
                markPaid.Parameters.AddWithValue("@paymentId", paymentId);
                markPaid.Parameters.AddWithValue("@paidAtUtc", DateTime.UtcNow);
                markPaid.Parameters.AddWithValue("@bookingId", bookingId);
                if (await markPaid.ExecuteNonQueryAsync(cancellationToken) != 1)
                {
                    throw new InvalidOperationException("The booking payment status could not be updated.");
                }
            }

            await transaction.CommitAsync(cancellationToken);
            return new PaymentCompletionResult(ticketCode, null);
        }

        private static async Task EnsureCustomerForCompletedBookingAsync(
            MySqlConnection connection,
            MySqlTransaction transaction,
            int bookingId,
            CancellationToken cancellationToken)
        {
            int? customerId;
            string? customerName;
            string? customerMobileNumber;
            await using (var command = new MySqlCommand(
                """
                SELECT `CustomerId`, `CustomerNameSnapshot`, `CustomerMobileNumberSnapshot`
                FROM `TicketBookings`
                WHERE `Id` = @bookingId
                FOR UPDATE
                """,
                connection,
                transaction))
            {
                command.Parameters.AddWithValue("@bookingId", bookingId);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken))
                {
                    throw new InvalidOperationException("The booking details could not be found.");
                }

                customerId = reader.IsDBNull(reader.GetOrdinal("CustomerId"))
                    ? null
                    : reader.GetInt32("CustomerId");
                customerName = reader.IsDBNull(reader.GetOrdinal("CustomerNameSnapshot"))
                    ? null
                    : reader.GetString("CustomerNameSnapshot");
                customerMobileNumber = reader.IsDBNull(reader.GetOrdinal("CustomerMobileNumberSnapshot"))
                    ? null
                    : reader.GetString("CustomerMobileNumberSnapshot");
                await reader.CloseAsync();
            }

            if (customerId.HasValue)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(customerName) || string.IsNullOrWhiteSpace(customerMobileNumber))
            {
                throw new InvalidOperationException("The booking is missing the customer's name or mobile number.");
            }

            await using var insertCustomer = new MySqlCommand(
                """
                INSERT INTO `Customers` (`Name`, `MobileNumber`)
                VALUES (@name, @mobileNumber)
                """,
                connection,
                transaction);
            insertCustomer.Parameters.AddWithValue("@name", customerName);
            insertCustomer.Parameters.AddWithValue("@mobileNumber", customerMobileNumber);
            await insertCustomer.ExecuteNonQueryAsync(cancellationToken);
            var newCustomerId = checked((int)insertCustomer.LastInsertedId);

            await using var updateBooking = new MySqlCommand(
                """
                UPDATE `TicketBookings`
                SET `CustomerId` = @customerId
                WHERE `Id` = @bookingId AND `CustomerId` IS NULL
                """,
                connection,
                transaction);
            updateBooking.Parameters.AddWithValue("@customerId", newCustomerId);
            updateBooking.Parameters.AddWithValue("@bookingId", bookingId);
            if (await updateBooking.ExecuteNonQueryAsync(cancellationToken) != 1)
            {
                throw new InvalidOperationException("The customer profile could not be linked to the paid booking.");
            }
        }

        public async Task<MovieTicket?> FindPaidTicketAsync(
            string ticketCode,
            CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                """
                SELECT b.`Id`, m.`Name` AS `MovieName`,
                       COALESCE(b.`CustomerNameSnapshot`, c.`Name`) AS `CustomerName`,
                       COALESCE(b.`CustomerMobileNumberSnapshot`, c.`MobileNumber`) AS `CustomerMobileNumber`,
                       b.`TicketCount`, b.`TicketPrice`, b.`Subtotal`, b.`Discount`,
                       b.`Total`, b.`CouponCode`, b.`CreatedAtUtc`,
                       s.`Id` AS `ShowtimeId`, s.`MovieId`, s.`StartsAtUtc`, s.`ScreenName`, s.`Format`,
                       p.`TicketCode`, p.`TicketNumber`, p.`RazorpayPaymentId`, p.`PaidAtUtc`
                FROM `TicketPaymentDetails` p
                INNER JOIN `TicketBookings` b ON b.`Id` = p.`BookingId`
                INNER JOIN `Movies` m ON m.`Id` = b.`MovieId`
                LEFT JOIN `Customers` c ON c.`Id` = b.`CustomerId`
                INNER JOIN `Showtimes` s ON s.`Id` = p.`ShowtimeId`
                WHERE p.`TicketCode` = @ticketCode
                  AND p.`Status` IN ('Paid', 'Free', 'CounterCash', 'CounterOnline')
                """,
                connection);
            command.Parameters.AddWithValue("@ticketCode", ticketCode);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            var booking = ReadBooking(reader);
            var showtime = ReadShowtime(reader, "ShowtimeId");
            var savedTicketCode = reader.GetString("TicketCode");
            var ticketNumber = reader.GetInt32("TicketNumber");
            var paymentId = reader.IsDBNull(reader.GetOrdinal("RazorpayPaymentId"))
                ? null
                : reader.GetString("RazorpayPaymentId");
            var paidAtUtc = AsUtc(reader.GetDateTime("PaidAtUtc"));
            await reader.CloseAsync();

            var seats = await GetBookingSeatsAsync(connection, booking.Id, "Sold", cancellationToken);
            return new MovieTicket(booking, showtime, seats, savedTicketCode, ticketNumber, paymentId, paidAtUtc);
        }

        public async Task<IReadOnlyList<CustomerTicketSummary>> GetCustomerTicketsAsync(
            int customerId,
            CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                """
                SELECT p.`TicketCode`, p.`TicketNumber`, m.`Name` AS `MovieName`,
                       s.`StartsAtUtc`, s.`ScreenName`, b.`Total`, p.`Status`,
                       COALESCE(GROUP_CONCAT(ss.`SeatNumber` ORDER BY ss.`SeatNumber` SEPARATOR ', '), '') AS `Seats`,
                       (p.`Status` IN ('Paid', 'Free', 'CounterCash', 'CounterOnline')
                        AND s.`StartsAtUtc` > UTC_TIMESTAMP()) AS `CanCancel`
                FROM `TicketPaymentDetails` p
                INNER JOIN `TicketBookings` b ON b.`Id` = p.`BookingId`
                INNER JOIN `Movies` m ON m.`Id` = b.`MovieId`
                INNER JOIN `Showtimes` s ON s.`Id` = p.`ShowtimeId`
                LEFT JOIN `ShowtimeSeats` ss
                    ON ss.`BookingId` = b.`Id` AND ss.`Status` IN ('Sold', 'Available')
                WHERE b.`CustomerId` = @customerId
                  AND p.`Status` IN ('Paid', 'Free', 'CounterCash', 'CounterOnline', 'Cancelled')
                GROUP BY p.`TicketCode`, p.`TicketNumber`, m.`Name`, s.`StartsAtUtc`,
                         s.`ScreenName`, b.`Total`, p.`Status`
                ORDER BY s.`StartsAtUtc` DESC, p.`TicketNumber` DESC
                """,
                connection);
            command.Parameters.AddWithValue("@customerId", customerId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var tickets = new List<CustomerTicketSummary>();
            while (await reader.ReadAsync(cancellationToken))
            {
                tickets.Add(new CustomerTicketSummary(
                    reader.GetString("TicketCode"),
                    reader.GetInt32("TicketNumber"),
                    reader.GetString("MovieName"),
                    AsUtc(reader.GetDateTime("StartsAtUtc")),
                    reader.GetString("ScreenName"),
                    reader.GetString("Seats"),
                    reader.GetDecimal("Total"),
                    reader.GetString("Status"),
                    reader.GetBoolean("CanCancel")));
            }
            return tickets;
        }

        public async Task<bool> CancelTicketAsync(
            string ticketCode,
            int? customerId,
            int? cancelledByAccountId,
            bool isCustomerRequest,
            CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            int bookingId;
            string status;
            DateTime startsAtUtc;
            int? bookingCustomerId;
            decimal total;
            var isTicketNumber = ticketCode.Length == 8
                && ticketCode.All(character => character is >= '0' and <= '9');
            await using (var findTicket = new MySqlCommand(
                """
                SELECT p.`BookingId`, p.`Status`, p.`ShowtimeId`, b.`CustomerId`, b.`Total`
                FROM `TicketPaymentDetails` p
                INNER JOIN `TicketBookings` b ON b.`Id` = p.`BookingId`
                WHERE p.`TicketCode` = @ticketCode
                   OR (@ticketNumber IS NOT NULL AND p.`TicketNumber` = @ticketNumber)
                FOR UPDATE
                """,
                connection,
                transaction))
            {
                findTicket.Parameters.AddWithValue("@ticketCode", ticketCode);
                findTicket.Parameters.AddWithValue(
                    "@ticketNumber",
                    isTicketNumber ? Convert.ToInt32(ticketCode, System.Globalization.CultureInfo.InvariantCulture) : DBNull.Value);
                await using var reader = await findTicket.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken))
                {
                    return false;
                }
                bookingId = reader.GetInt32("BookingId");
                status = reader.GetString("Status");
                bookingCustomerId = reader.IsDBNull(reader.GetOrdinal("CustomerId"))
                    ? null
                    : reader.GetInt32("CustomerId");
                total = reader.GetDecimal("Total");
                var showtimeId = reader.GetInt32("ShowtimeId");
                await reader.CloseAsync();

                await using var showtimeQuery = new MySqlCommand(
                    "SELECT `StartsAtUtc` FROM `Showtimes` WHERE `Id` = @id",
                    connection,
                    transaction);
                showtimeQuery.Parameters.AddWithValue("@id", showtimeId);
                var result = await showtimeQuery.ExecuteScalarAsync(cancellationToken);
                if (result is not DateTime startsAt)
                {
                    return false;
                }
                startsAtUtc = AsUtc(startsAt);
            }

            var cancellableStatuses = new[] { "Paid", "Free", "CounterCash", "CounterOnline" };
            if (!cancellableStatuses.Contains(status, StringComparer.Ordinal)
                || startsAtUtc <= DateTime.UtcNow
                || (isCustomerRequest && (!customerId.HasValue || bookingCustomerId != customerId)))
            {
                return false;
            }

            await using (var updateStatus = new MySqlCommand(
                """
                UPDATE `TicketPaymentDetails`
                SET `Status` = 'Cancelled', `CancelledAtUtc` = @cancelledAtUtc,
                    `CancelledByAccountId` = @cancelledBy, `RefundStatus` = @refundStatus
                WHERE `BookingId` = @bookingId AND `Status` = @status
                """,
                connection,
                transaction))
            {
                updateStatus.Parameters.AddWithValue("@cancelledAtUtc", DateTime.UtcNow);
                updateStatus.Parameters.AddWithValue(
                    "@cancelledBy",
                    cancelledByAccountId.HasValue ? cancelledByAccountId.Value : DBNull.Value);
                updateStatus.Parameters.AddWithValue("@refundStatus", total > 0m ? "ManualRefundRequired" : "NotRequired");
                updateStatus.Parameters.AddWithValue("@bookingId", bookingId);
                updateStatus.Parameters.AddWithValue("@status", status);
                if (await updateStatus.ExecuteNonQueryAsync(cancellationToken) != 1)
                {
                    return false;
                }
            }

            await using (var releaseSeats = new MySqlCommand(
                """
                UPDATE `ShowtimeSeats`
                SET `Status` = 'Available', `HoldExpiresAtUtc` = NULL
                WHERE `BookingId` = @bookingId AND `Status` = 'Sold'
                """,
                connection,
                transaction))
            {
                releaseSeats.Parameters.AddWithValue("@bookingId", bookingId);
                await releaseSeats.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return true;
        }

        private async Task SeedShowtimesAsync(MySqlConnection connection, CancellationToken cancellationToken)
        {
            var movies = new List<Movie>();
            await using (var moviesCommand = new MySqlCommand(
                "SELECT `Id`, `Name` FROM `Movies` ORDER BY `Id`",
                connection))
            await using (var reader = await moviesCommand.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    movies.Add(new Movie
                    {
                        Id = reader.GetInt32("Id"),
                        Name = reader.GetString("Name")
                    });
                }
            }

            var indiaTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
            var nowInIndia = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, indiaTimeZone);
            var showTimes = new[] { (Hour: 18, Minute: 30), (Hour: 21, Minute: 30) };

            foreach (var dayOffset in Enumerable.Range(0, 7))
            {
                var showDate = nowInIndia.Date.AddDays(dayOffset);
                foreach (var slot in showTimes)
                {
                    var localShowtime = DateTime.SpecifyKind(
                        showDate.AddHours(slot.Hour).AddMinutes(slot.Minute),
                        DateTimeKind.Unspecified);
                    if (localShowtime <= nowInIndia)
                    {
                        continue;
                    }

                    var startsAtUtc = TimeZoneInfo.ConvertTimeToUtc(localShowtime, indiaTimeZone);
                    foreach (var movie in movies)
                    {
                        await using var insertShowtime = new MySqlCommand(
                            """
                            INSERT IGNORE INTO `Showtimes` (`MovieId`, `StartsAtUtc`, `ScreenName`)
                            VALUES (@movieId, @startsAtUtc, 'Audi 1')
                            """,
                            connection);
                        insertShowtime.Parameters.AddWithValue("@movieId", movie.Id);
                        insertShowtime.Parameters.AddWithValue("@startsAtUtc", startsAtUtc);
                        await insertShowtime.ExecuteNonQueryAsync(cancellationToken);

                        await using var findShowtime = new MySqlCommand(
                            """
                            SELECT `Id` FROM `Showtimes`
                            WHERE `MovieId` = @movieId AND `StartsAtUtc` = @startsAtUtc
                              AND `ScreenName` = 'Audi 1'
                            """,
                            connection);
                        findShowtime.Parameters.AddWithValue("@movieId", movie.Id);
                        findShowtime.Parameters.AddWithValue("@startsAtUtc", startsAtUtc);
                        var showtimeId = Convert.ToInt32(
                            await findShowtime.ExecuteScalarAsync(cancellationToken));

                        var seatValues = SeatNumbers
                            .Select((seat, index) => $"(@showtimeId, @seat{index})");
                        await using var seedSeats = new MySqlCommand(
                            $"INSERT IGNORE INTO `ShowtimeSeats` (`ShowtimeId`, `SeatNumber`) VALUES {string.Join(", ", seatValues)}",
                            connection);
                        seedSeats.Parameters.AddWithValue("@showtimeId", showtimeId);
                        for (var index = 0; index < SeatNumbers.Length; index++)
                        {
                            seedSeats.Parameters.AddWithValue($"@seat{index}", SeatNumbers[index]);
                        }

                        await seedSeats.ExecuteNonQueryAsync(cancellationToken);
                    }
                }
            }
        }

        private static async Task RenameShowtimeScreenAsync(
            MySqlConnection connection,
            CancellationToken cancellationToken)
        {
            await using var command = new MySqlCommand(
                """
                UPDATE `Showtimes`
                SET `ScreenName` = 'Audi 1'
                WHERE `ScreenName` = 'Nidly Hall 1'
                """,
                connection);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        private static async Task EnsureTicketNumberSchemaAsync(
            MySqlConnection connection,
            CancellationToken cancellationToken)
        {
            await using var checkColumn = new MySqlCommand(
                """
                SELECT COUNT(*)
                FROM information_schema.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                  AND TABLE_NAME = 'TicketPaymentDetails'
                  AND COLUMN_NAME = 'TicketNumber'
                """,
                connection);
            if (Convert.ToInt32(await checkColumn.ExecuteScalarAsync(cancellationToken)) == 0)
            {
                await using var addColumn = new MySqlCommand(
                    "ALTER TABLE `TicketPaymentDetails` ADD COLUMN `TicketNumber` INT UNSIGNED NULL",
                    connection);
                await addColumn.ExecuteNonQueryAsync(cancellationToken);
            }

            var unnumberedBookingIds = new List<int>();
            await using (var findUnnumbered = new MySqlCommand(
                "SELECT `BookingId` FROM `TicketPaymentDetails` WHERE `TicketNumber` IS NULL",
                connection))
            await using (var reader = await findUnnumbered.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    unnumberedBookingIds.Add(reader.GetInt32("BookingId"));
                }
            }

            foreach (var bookingId in unnumberedBookingIds)
            {
                var ticketNumber = await GenerateTicketNumberAsync(connection, null, cancellationToken);
                await using var updateTicketNumber = new MySqlCommand(
                    """
                    UPDATE `TicketPaymentDetails`
                    SET `TicketNumber` = @ticketNumber
                    WHERE `BookingId` = @bookingId AND `TicketNumber` IS NULL
                    """,
                    connection);
                updateTicketNumber.Parameters.AddWithValue("@ticketNumber", ticketNumber);
                updateTicketNumber.Parameters.AddWithValue("@bookingId", bookingId);
                await updateTicketNumber.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var checkIndex = new MySqlCommand(
                """
                SELECT COUNT(*)
                FROM information_schema.STATISTICS
                WHERE TABLE_SCHEMA = DATABASE()
                  AND TABLE_NAME = 'TicketPaymentDetails'
                  AND INDEX_NAME = 'UQ_TicketPaymentDetails_TicketNumber'
                """,
                connection);
            if (Convert.ToInt32(await checkIndex.ExecuteScalarAsync(cancellationToken)) == 0)
            {
                await using var addIndex = new MySqlCommand(
                    "ALTER TABLE `TicketPaymentDetails` ADD UNIQUE KEY `UQ_TicketPaymentDetails_TicketNumber` (`TicketNumber`)",
                    connection);
                await addIndex.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var checkNullability = new MySqlCommand(
                """
                SELECT `IS_NULLABLE`
                FROM information_schema.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                  AND TABLE_NAME = 'TicketPaymentDetails'
                  AND COLUMN_NAME = 'TicketNumber'
                """,
                connection);
            if (string.Equals(
                    Convert.ToString(await checkNullability.ExecuteScalarAsync(cancellationToken)),
                    "YES",
                    StringComparison.Ordinal))
            {
                await using var makeRequired = new MySqlCommand(
                    "ALTER TABLE `TicketPaymentDetails` MODIFY COLUMN `TicketNumber` INT UNSIGNED NOT NULL",
                    connection);
                await makeRequired.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        private static async Task EnsureShowtimeFormatSchemaAsync(
            MySqlConnection connection,
            CancellationToken cancellationToken)
        {
            await using var checkColumn = new MySqlCommand(
                """
                SELECT COUNT(*)
                FROM information_schema.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                  AND TABLE_NAME = 'Showtimes'
                  AND COLUMN_NAME = 'Format'
                """,
                connection);
            if (Convert.ToInt32(await checkColumn.ExecuteScalarAsync(cancellationToken)) == 0)
            {
                await using var addColumn = new MySqlCommand(
                    "ALTER TABLE `Showtimes` ADD COLUMN `Format` VARCHAR(2) NOT NULL DEFAULT '2D'",
                    connection);
                await addColumn.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        private static async Task<int> GenerateTicketNumberAsync(
            MySqlConnection connection,
            MySqlTransaction? transaction,
            CancellationToken cancellationToken)
        {
            for (var attempt = 0; attempt < 100; attempt++)
            {
                var ticketNumber = RandomNumberGenerator.GetInt32(10_000_000, 100_000_000);
                await using var checkNumber = new MySqlCommand(
                    "SELECT EXISTS(SELECT 1 FROM `TicketPaymentDetails` WHERE `TicketNumber` = @ticketNumber)",
                    connection,
                    transaction);
                checkNumber.Parameters.AddWithValue("@ticketNumber", ticketNumber);
                if (Convert.ToInt32(await checkNumber.ExecuteScalarAsync(cancellationToken)) == 0)
                {
                    return ticketNumber;
                }
            }

            throw new InvalidOperationException("A unique 8-digit ticket number could not be generated.");
        }

        private static async Task ReleaseExpiredSeatsAsync(
            MySqlConnection connection,
            MySqlTransaction transaction,
            int showtimeId,
            DateTime now,
            CancellationToken cancellationToken)
        {
            await using var command = new MySqlCommand(
                """
                UPDATE `ShowtimeSeats`
                SET `Status` = 'Available', `BookingId` = NULL, `HoldExpiresAtUtc` = NULL
                WHERE `ShowtimeId` = @showtimeId
                  AND `Status` = 'Held'
                  AND `HoldExpiresAtUtc` <= @now
                """,
                connection,
                transaction);
            command.Parameters.AddWithValue("@showtimeId", showtimeId);
            command.Parameters.AddWithValue("@now", now);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        private static async Task ExpireBookingAsync(
            MySqlConnection connection,
            MySqlTransaction transaction,
            int bookingId,
            CancellationToken cancellationToken)
        {
            await using (var releaseSeats = new MySqlCommand(
                """
                UPDATE `ShowtimeSeats`
                SET `Status` = 'Available', `BookingId` = NULL, `HoldExpiresAtUtc` = NULL
                WHERE `BookingId` = @bookingId AND `Status` = 'Held'
                """,
                connection,
                transaction))
            {
                releaseSeats.Parameters.AddWithValue("@bookingId", bookingId);
                await releaseSeats.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var updateStatus = new MySqlCommand(
                """
                UPDATE `TicketPaymentDetails`
                SET `Status` = 'Expired'
                WHERE `BookingId` = @bookingId AND `Status` = 'Pending'
                """,
                connection,
                transaction);
            updateStatus.Parameters.AddWithValue("@bookingId", bookingId);
            await updateStatus.ExecuteNonQueryAsync(cancellationToken);
        }

        private static async Task<int> GetBookingTicketCountAsync(
            MySqlConnection connection,
            MySqlTransaction transaction,
            int bookingId,
            CancellationToken cancellationToken)
        {
            await using var command = new MySqlCommand(
                "SELECT `TicketCount` FROM `TicketBookings` WHERE `Id` = @bookingId",
                connection,
                transaction);
            command.Parameters.AddWithValue("@bookingId", bookingId);
            var result = await command.ExecuteScalarAsync(cancellationToken);
            return result is null ? 0 : Convert.ToInt32(result);
        }

        private static async Task<IReadOnlyList<string>> GetBookingSeatsAsync(
            MySqlConnection connection,
            int bookingId,
            string status,
            CancellationToken cancellationToken)
        {
            await using var command = new MySqlCommand(
                """
                SELECT `SeatNumber` FROM `ShowtimeSeats`
                WHERE `BookingId` = @bookingId AND `Status` = @status
                ORDER BY `SeatNumber`
                """,
                connection);
            command.Parameters.AddWithValue("@bookingId", bookingId);
            command.Parameters.AddWithValue("@status", status);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            var seats = new List<string>();
            while (await reader.ReadAsync(cancellationToken))
            {
                seats.Add(reader.GetString("SeatNumber"));
            }

            return seats;
        }

        private async Task<MySqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
        {
            var connection = new MySqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            return connection;
        }

        private static async Task<Showtime?> FindShowtimeAsync(
            MySqlConnection connection,
            MySqlTransaction transaction,
            int id,
            CancellationToken cancellationToken)
        {
            await using var command = new MySqlCommand(
                """
                SELECT s.`Id`, s.`MovieId`, m.`Name` AS `MovieName`,
                       s.`StartsAtUtc`, s.`ScreenName`, s.`Format`
                FROM `Showtimes` s
                INNER JOIN `Movies` m ON m.`Id` = s.`MovieId`
                WHERE s.`Id` = @id AND s.`StartsAtUtc` > UTC_TIMESTAMP()
                FOR UPDATE
                """,
                connection,
                transaction);
            command.Parameters.AddWithValue("@id", id);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            return await reader.ReadAsync(cancellationToken)
                ? ReadShowtime(reader)
                : null;
        }

        private static async Task<Customer?> FindCustomerAsync(
            MySqlConnection connection,
            MySqlTransaction transaction,
            int id,
            CancellationToken cancellationToken)
        {
            await using var command = new MySqlCommand(
                "SELECT `Id`, `Name`, `MobileNumber` FROM `Customers` WHERE `Id` = @id",
                connection,
                transaction);
            command.Parameters.AddWithValue("@id", id);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            return await reader.ReadAsync(cancellationToken)
                ? new Customer
                {
                    Id = reader.GetInt32("Id"),
                    Name = reader.GetString("Name"),
                    MobileNumber = reader.IsDBNull(reader.GetOrdinal("MobileNumber"))
                        ? null
                        : reader.GetString("MobileNumber")
                }
                : null;
        }

        private static async Task<Movie?> FindMovieAsync(
            MySqlConnection connection,
            MySqlTransaction transaction,
            int id,
            CancellationToken cancellationToken)
        {
            await using var command = new MySqlCommand(
                "SELECT `Id`, `Name` FROM `Movies` WHERE `Id` = @id",
                connection,
                transaction);
            command.Parameters.AddWithValue("@id", id);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            return await reader.ReadAsync(cancellationToken)
                ? new Movie { Id = reader.GetInt32("Id"), Name = reader.GetString("Name") }
                : null;
        }

        private static async Task<Coupon?> FindCouponAsync(
            MySqlConnection connection,
            MySqlTransaction transaction,
            string code,
            CancellationToken cancellationToken)
        {
            await using var command = new MySqlCommand(
                """
                SELECT `Code`, `DiscountPercent`, `ValidThrough`, `IsActive`
                FROM `Coupons`
                WHERE `Code` = @code
                FOR UPDATE
                """,
                connection,
                transaction);
            command.Parameters.AddWithValue("@code", code);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            return await reader.ReadAsync(cancellationToken)
                ? new Coupon(
                    Code: reader.GetString("Code"),
                    DiscountPercent: reader.GetDecimal("DiscountPercent"),
                    ValidThrough: DateOnly.FromDateTime(reader.GetDateTime("ValidThrough")),
                    IsActive: reader.GetBoolean("IsActive"))
                : null;
        }

        private static Showtime ReadShowtime(MySqlDataReader reader, string idColumn = "Id") => new(
            Id: reader.GetInt32(idColumn),
            MovieId: reader.GetInt32("MovieId"),
            MovieName: reader.GetString("MovieName"),
            StartsAtUtc: AsUtc(reader.GetDateTime("StartsAtUtc")),
            ScreenName: reader.GetString("ScreenName"),
            Format: reader.GetString("Format"));

        private static TicketBooking ReadBooking(MySqlDataReader reader) => new(
            Id: reader.GetInt32("Id"),
            MovieName: reader.GetString("MovieName"),
            CustomerName: reader.GetString("CustomerName"),
            CustomerMobileNumber: reader.IsDBNull(reader.GetOrdinal("CustomerMobileNumber"))
                ? null
                : reader.GetString("CustomerMobileNumber"),
            TicketCount: reader.GetInt32("TicketCount"),
            TicketPrice: reader.GetDecimal("TicketPrice"),
            Subtotal: reader.GetDecimal("Subtotal"),
            Discount: reader.GetDecimal("Discount"),
            Total: reader.GetDecimal("Total"),
            CouponCode: reader.IsDBNull(reader.GetOrdinal("CouponCode"))
                ? null
                : reader.GetString("CouponCode"),
            CreatedAtUtc: AsUtc(reader.GetDateTime("CreatedAtUtc")));

        private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
    }
}
