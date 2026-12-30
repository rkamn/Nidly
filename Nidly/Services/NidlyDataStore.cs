using MySqlConnector;
using Nidly.Models;

namespace Nidly.Services
{
    public sealed class NidlyDataStore(string connectionString)
    {
        public async Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            await using var connection = new MySqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);

            var schemaStatements = new[]
            {
                """
                CREATE TABLE IF NOT EXISTS `Movies` (
                    `Id` INT NOT NULL AUTO_INCREMENT,
                    `Name` VARCHAR(150) NOT NULL,
                    PRIMARY KEY (`Id`)
                ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4
                """,
                """
                CREATE TABLE IF NOT EXISTS `Customers` (
                    `Id` INT NOT NULL AUTO_INCREMENT,
                    `Name` VARCHAR(150) NOT NULL,
                    `MobileNumber` VARCHAR(24) NULL,
                    PRIMARY KEY (`Id`)
                ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4
                """,
                """
                CREATE TABLE IF NOT EXISTS `Coupons` (
                    `Code` VARCHAR(32) NOT NULL,
                    `DiscountPercent` DECIMAL(5,2) NOT NULL,
                    `ValidThrough` DATE NOT NULL,
                    `IsActive` BOOLEAN NOT NULL DEFAULT TRUE,
                    PRIMARY KEY (`Code`)
                ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4
                """,
                """
                CREATE TABLE IF NOT EXISTS `TicketBookings` (
                    `Id` INT NOT NULL AUTO_INCREMENT,
                    `MovieId` INT NOT NULL,
                    `CustomerId` INT NULL,
                    `CustomerNameSnapshot` VARCHAR(150) NULL,
                    `CustomerMobileNumberSnapshot` VARCHAR(24) NULL,
                    `TicketCount` INT NOT NULL,
                    `TicketPrice` DECIMAL(10,2) NOT NULL,
                    `Subtotal` DECIMAL(12,2) NOT NULL,
                    `Discount` DECIMAL(12,2) NOT NULL,
                    `Total` DECIMAL(12,2) NOT NULL,
                    `CouponCode` VARCHAR(32) NULL,
                    `CreatedAtUtc` DATETIME(6) NOT NULL,
                    PRIMARY KEY (`Id`),
                    CONSTRAINT `FK_TicketBookings_Movies` FOREIGN KEY (`MovieId`) REFERENCES `Movies` (`Id`),
                    CONSTRAINT `FK_TicketBookings_Customers` FOREIGN KEY (`CustomerId`) REFERENCES `Customers` (`Id`),
                    CONSTRAINT `FK_TicketBookings_Coupons` FOREIGN KEY (`CouponCode`) REFERENCES `Coupons` (`Code`)
                ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4
                """
            };

            foreach (var statement in schemaStatements)
            {
                await using var command = new MySqlCommand(statement, connection);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await EnsureCustomerMobileNumberColumnAsync(connection, cancellationToken);
            await EnsureTicketBookingCustomerSnapshotSchemaAsync(connection, cancellationToken);

            foreach (var movie in DemoCatalog.Movies)
            {
                await using var command = new MySqlCommand(
                    "INSERT IGNORE INTO `Movies` (`Id`, `Name`) VALUES (@id, @name)",
                    connection);
                command.Parameters.AddWithValue("@id", movie.Id);
                command.Parameters.AddWithValue("@name", movie.Name);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            foreach (var customer in DemoCatalog.Customers)
            {
                await using var command = new MySqlCommand(
                    "INSERT IGNORE INTO `Customers` (`Id`, `Name`) VALUES (@id, @name)",
                    connection);
                command.Parameters.AddWithValue("@id", customer.Id);
                command.Parameters.AddWithValue("@name", customer.Name);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var couponCommand = new MySqlCommand(
                """
                INSERT INTO `Coupons` (`Code`, `DiscountPercent`, `ValidThrough`, `IsActive`)
                VALUES (@code, @discountPercent, @validThrough, TRUE)
                ON DUPLICATE KEY UPDATE
                    `DiscountPercent` = @discountPercent,
                    `ValidThrough` = @validThrough,
                    `IsActive` = TRUE
                """,
                connection);
            couponCommand.Parameters.AddWithValue("@code", BookingPolicy.NewYearCouponCode);
            couponCommand.Parameters.AddWithValue("@discountPercent", BookingPolicy.NewYearDiscountPercent);
            couponCommand.Parameters.Add("@validThrough", MySqlDbType.Date).Value =
                BookingPolicy.NewYearValidThrough.ToDateTime(TimeOnly.MinValue);
            await couponCommand.ExecuteNonQueryAsync(cancellationToken);

            await using var freeCouponCommand = new MySqlCommand(
                """
                INSERT INTO `Coupons` (`Code`, `DiscountPercent`, `ValidThrough`, `IsActive`)
                VALUES (@code, @discountPercent, @validThrough, TRUE)
                ON DUPLICATE KEY UPDATE
                    `DiscountPercent` = @discountPercent,
                    `ValidThrough` = @validThrough,
                    `IsActive` = TRUE
                """,
                connection);
            freeCouponCommand.Parameters.AddWithValue("@code", BookingPolicy.FreeCouponCode);
            freeCouponCommand.Parameters.AddWithValue("@discountPercent", BookingPolicy.FreeCouponDiscountPercent);
            freeCouponCommand.Parameters.Add("@validThrough", MySqlDbType.Date).Value =
                BookingPolicy.NewYearValidThrough.ToDateTime(TimeOnly.MinValue);
            await freeCouponCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<Movie>> GetMoviesAsync(CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                "SELECT `Id`, `Name` FROM `Movies` ORDER BY `Name`",
                connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            var movies = new List<Movie>();
            while (await reader.ReadAsync(cancellationToken))
            {
                movies.Add(new Movie
                {
                    Id = reader.GetInt32("Id"),
                    Name = reader.GetString("Name")
                });
            }

            return movies;
        }

        public async Task<IReadOnlyList<Customer>> GetCustomersAsync(CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                "SELECT `Id`, `Name`, `MobileNumber` FROM `Customers` ORDER BY `Name`",
                connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            var customers = new List<Customer>();
            while (await reader.ReadAsync(cancellationToken))
            {
                customers.Add(new Customer
                {
                    Id = reader.GetInt32("Id"),
                    Name = reader.GetString("Name"),
                    MobileNumber = reader.IsDBNull(reader.GetOrdinal("MobileNumber"))
                        ? null
                        : reader.GetString("MobileNumber")
                });
            }

            return customers;
        }

        public async Task<Customer?> FindCustomerAsync(int id, CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                "SELECT `Id`, `Name`, `MobileNumber` FROM `Customers` WHERE `Id` = @id",
                connection);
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

        public async Task<IReadOnlyList<Customer>> FindCustomersByMobileNumberAsync(
            string mobileNumber,
            CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                """
                SELECT `Id`, `Name`, `MobileNumber`
                FROM `Customers`
                WHERE `MobileNumber` = @mobileNumber
                ORDER BY `Id`
                LIMIT 2
                """,
                connection);
            command.Parameters.AddWithValue("@mobileNumber", mobileNumber);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            var customers = new List<Customer>();
            while (await reader.ReadAsync(cancellationToken))
            {
                customers.Add(new Customer
                {
                    Id = reader.GetInt32("Id"),
                    Name = reader.GetString("Name"),
                    MobileNumber = reader.IsDBNull(reader.GetOrdinal("MobileNumber"))
                        ? null
                        : reader.GetString("MobileNumber")
                });
            }

            return customers;
        }

        public async Task UpdateCustomerMobileNumberAsync(
            int customerId,
            string mobileNumber,
            CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                "UPDATE `Customers` SET `MobileNumber` = @mobileNumber WHERE `Id` = @id",
                connection);
            command.Parameters.AddWithValue("@mobileNumber", mobileNumber);
            command.Parameters.AddWithValue("@id", customerId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<Coupon?> FindCouponAsync(string code, CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            return await FindCouponAsync(connection, null, code, cancellationToken);
        }

        private async Task<MySqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
        {
            var connection = new MySqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            return connection;
        }

        private static async Task EnsureCustomerMobileNumberColumnAsync(
            MySqlConnection connection,
            CancellationToken cancellationToken)
        {
            await using var checkColumn = new MySqlCommand(
                """
                SELECT COUNT(*)
                FROM information_schema.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                  AND TABLE_NAME = 'Customers'
                  AND COLUMN_NAME = 'MobileNumber'
                """,
                connection);

            if (Convert.ToInt32(await checkColumn.ExecuteScalarAsync(cancellationToken)) == 0)
            {
                await using var addColumn = new MySqlCommand(
                    "ALTER TABLE `Customers` ADD COLUMN `MobileNumber` VARCHAR(24) NULL AFTER `Name`",
                    connection);
                await addColumn.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        private static async Task EnsureTicketBookingCustomerSnapshotSchemaAsync(
            MySqlConnection connection,
            CancellationToken cancellationToken)
        {
            await using (var checkCustomerId = new MySqlCommand(
                """
                SELECT `IS_NULLABLE`
                FROM information_schema.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE()
                  AND TABLE_NAME = 'TicketBookings'
                  AND COLUMN_NAME = 'CustomerId'
                """,
                connection))
            {
                var nullable = await checkCustomerId.ExecuteScalarAsync(cancellationToken);
                if (nullable is string value && value == "NO")
                {
                    await using var allowMissingCustomer = new MySqlCommand(
                        "ALTER TABLE `TicketBookings` MODIFY COLUMN `CustomerId` INT NULL",
                        connection);
                    await allowMissingCustomer.ExecuteNonQueryAsync(cancellationToken);
                }
            }

            foreach (var column in new[]
            {
                ("CustomerNameSnapshot", "VARCHAR(150) NULL"),
                ("CustomerMobileNumberSnapshot", "VARCHAR(24) NULL")
            })
            {
                await using var checkColumn = new MySqlCommand(
                    """
                    SELECT COUNT(*)
                    FROM information_schema.COLUMNS
                    WHERE TABLE_SCHEMA = DATABASE()
                      AND TABLE_NAME = 'TicketBookings'
                      AND COLUMN_NAME = @columnName
                    """,
                    connection);
                checkColumn.Parameters.AddWithValue("@columnName", column.Item1);

                if (Convert.ToInt32(await checkColumn.ExecuteScalarAsync(cancellationToken)) == 0)
                {
                    await using var addColumn = new MySqlCommand(
                        $"ALTER TABLE `TicketBookings` ADD COLUMN `{column.Item1}` {column.Item2}",
                        connection);
                    await addColumn.ExecuteNonQueryAsync(cancellationToken);
                }
            }

            await using var backfillSnapshots = new MySqlCommand(
                """
                UPDATE `TicketBookings` b
                LEFT JOIN `Customers` c ON c.`Id` = b.`CustomerId`
                SET b.`CustomerNameSnapshot` = COALESCE(b.`CustomerNameSnapshot`, c.`Name`),
                    b.`CustomerMobileNumberSnapshot` = COALESCE(b.`CustomerMobileNumberSnapshot`, c.`MobileNumber`)
                WHERE b.`CustomerNameSnapshot` IS NULL
                   OR b.`CustomerMobileNumberSnapshot` IS NULL
                """,
                connection);
            await backfillSnapshots.ExecuteNonQueryAsync(cancellationToken);
        }

        private static async Task<Coupon?> FindCouponAsync(
            MySqlConnection connection,
            MySqlTransaction? transaction,
            string code,
            CancellationToken cancellationToken)
        {
            await using var command = new MySqlCommand(
                """
                SELECT `Code`, `DiscountPercent`, `ValidThrough`, `IsActive`
                FROM `Coupons`
                WHERE `Code` = @code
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
    }
}
