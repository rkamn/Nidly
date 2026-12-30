using MySqlConnector;
using Nidly.Models;
using Nidly.ViewModels;

namespace Nidly.Services
{
    public sealed class AdminConsoleStore(string connectionString)
    {
        public async Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            foreach (var statement in new[]
            {
                """
                CREATE TABLE IF NOT EXISTS `CinemaAccounts` (
                    `Id` INT NOT NULL AUTO_INCREMENT,
                    `Username` VARCHAR(50) NOT NULL,
                    `DisplayName` VARCHAR(150) NOT NULL,
                    `Role` VARCHAR(16) NOT NULL,
                    `CustomerId` INT NULL,
                    `MobileNumber` VARCHAR(24) NULL,
                    `PasswordHash` VARCHAR(512) NOT NULL,
                    `CanBook` BOOLEAN NOT NULL DEFAULT FALSE,
                    `CanCancel` BOOLEAN NOT NULL DEFAULT FALSE,
                    `IsActive` BOOLEAN NOT NULL DEFAULT TRUE,
                    `CreatedAtUtc` DATETIME(6) NOT NULL,
                    PRIMARY KEY (`Id`),
                    UNIQUE KEY `UQ_CinemaAccounts_Username` (`Username`),
                    UNIQUE KEY `UQ_CinemaAccounts_Customer` (`CustomerId`),
                    CONSTRAINT `FK_CinemaAccounts_Customers` FOREIGN KEY (`CustomerId`) REFERENCES `Customers` (`Id`)
                ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4
                """,
                """
                CREATE TABLE IF NOT EXISTS `Auditoriums` (
                    `Id` INT NOT NULL AUTO_INCREMENT,
                    `Name` VARCHAR(80) NOT NULL,
                    `Rows` INT NOT NULL,
                    `SeatsPerRow` INT NOT NULL,
                    `IsActive` BOOLEAN NOT NULL DEFAULT TRUE,
                    PRIMARY KEY (`Id`),
                    UNIQUE KEY `UQ_Auditoriums_Name` (`Name`)
                ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4
                """
            })
            {
                await using var command = new MySqlCommand(statement, connection);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await EnsureColumnAsync(connection, "TicketPaymentDetails", "PaymentMethod", "VARCHAR(24) NULL", cancellationToken);
            await EnsureColumnAsync(connection, "TicketPaymentDetails", "CreatedByAccountId", "INT NULL", cancellationToken);
            await EnsureColumnAsync(connection, "TicketPaymentDetails", "CancelledAtUtc", "DATETIME(6) NULL", cancellationToken);
            await EnsureColumnAsync(connection, "TicketPaymentDetails", "CancelledByAccountId", "INT NULL", cancellationToken);
            await EnsureColumnAsync(connection, "TicketPaymentDetails", "RefundStatus", "VARCHAR(32) NULL", cancellationToken);

            await using var seed = new MySqlCommand(
                "INSERT IGNORE INTO `Auditoriums` (`Name`, `Rows`, `SeatsPerRow`) VALUES ('Audi 1', 4, 10)",
                connection);
            await seed.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<RegisteredAccount?> FindAccountAsync(string username, CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                """
                SELECT `Id`, `Username`, `DisplayName`, `Role`, `CustomerId`, `MobileNumber`,
                       `PasswordHash`, `CanBook`, `CanCancel`, `IsActive`
                FROM `CinemaAccounts` WHERE LOWER(`Username`) = LOWER(@username) LIMIT 1
                """, connection);
            command.Parameters.AddWithValue("@username", username.Trim());
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? ReadAccount(reader) : null;
        }

        public async Task<RegisteredAccount?> FindAccountByIdAsync(int accountId, CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                """
                SELECT `Id`, `Username`, `DisplayName`, `Role`, `CustomerId`, `MobileNumber`,
                       `PasswordHash`, `CanBook`, `CanCancel`, `IsActive`
                FROM `CinemaAccounts` WHERE `Id` = @id
                """, connection);
            command.Parameters.AddWithValue("@id", accountId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? ReadAccount(reader) : null;
        }

        public async Task<bool> RegisterCustomerAsync(
            AccountRegistrationViewModel model,
            string passwordHash,
            CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            if (await UsernameExistsAsync(connection, transaction, model.Username, cancellationToken))
            {
                return false;
            }

            await using var createCustomer = new MySqlCommand(
                "INSERT INTO `Customers` (`Name`, `MobileNumber`) VALUES (@name, @mobile)",
                connection, transaction);
            createCustomer.Parameters.AddWithValue("@name", model.Name.Trim());
            createCustomer.Parameters.AddWithValue("@mobile", model.MobileNumber.Trim());
            await createCustomer.ExecuteNonQueryAsync(cancellationToken);
            var customerId = checked((int)createCustomer.LastInsertedId);

            await using var createAccount = new MySqlCommand(
                """
                INSERT INTO `CinemaAccounts`
                    (`Username`, `DisplayName`, `Role`, `CustomerId`, `MobileNumber`, `PasswordHash`,
                     `CanBook`, `CanCancel`, `IsActive`, `CreatedAtUtc`)
                VALUES (@username, @name, 'Customer', @customerId, @mobile, @passwordHash,
                        TRUE, FALSE, TRUE, @createdAtUtc)
                """, connection, transaction);
            createAccount.Parameters.AddWithValue("@username", model.Username.Trim());
            createAccount.Parameters.AddWithValue("@name", model.Name.Trim());
            createAccount.Parameters.AddWithValue("@customerId", customerId);
            createAccount.Parameters.AddWithValue("@mobile", model.MobileNumber.Trim());
            createAccount.Parameters.AddWithValue("@passwordHash", passwordHash);
            createAccount.Parameters.AddWithValue("@createdAtUtc", DateTime.UtcNow);
            await createAccount.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }

        public async Task<bool> CreateCounterAsync(
            CounterAccountViewModel model,
            string passwordHash,
            CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            if (await UsernameExistsAsync(connection, null, model.Username, cancellationToken))
            {
                return false;
            }

            await using var command = new MySqlCommand(
                """
                INSERT INTO `CinemaAccounts`
                    (`Username`, `DisplayName`, `Role`, `PasswordHash`, `CanBook`, `CanCancel`, `IsActive`, `CreatedAtUtc`)
                VALUES (@username, @name, 'Counter', @hash, @canBook, @canCancel, TRUE, @createdAtUtc)
                """, connection);
            command.Parameters.AddWithValue("@username", model.Username.Trim());
            command.Parameters.AddWithValue("@name", model.DisplayName.Trim());
            command.Parameters.AddWithValue("@hash", passwordHash);
            command.Parameters.AddWithValue("@canBook", model.CanBook);
            command.Parameters.AddWithValue("@canCancel", model.CanCancel);
            command.Parameters.AddWithValue("@createdAtUtc", DateTime.UtcNow);
            await command.ExecuteNonQueryAsync(cancellationToken);
            return true;
        }

        public async Task<IReadOnlyList<RegisteredAccount>> GetCountersAsync(CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                """
                SELECT `Id`, `Username`, `DisplayName`, `Role`, `CustomerId`, `MobileNumber`,
                       `PasswordHash`, `CanBook`, `CanCancel`, `IsActive`
                FROM `CinemaAccounts` WHERE `Role` = 'Counter' ORDER BY `DisplayName`
                """, connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var result = new List<RegisteredAccount>();
            while (await reader.ReadAsync(cancellationToken)) result.Add(ReadAccount(reader));
            return result;
        }

        public async Task<bool> UpdateCounterPermissionsAsync(
            int accountId, bool canBook, bool canCancel, bool isActive, CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                """
                UPDATE `CinemaAccounts` SET `CanBook` = @book, `CanCancel` = @cancel, `IsActive` = @active
                WHERE `Id` = @id AND `Role` = 'Counter'
                """, connection);
            command.Parameters.AddWithValue("@book", canBook);
            command.Parameters.AddWithValue("@cancel", canCancel);
            command.Parameters.AddWithValue("@active", isActive);
            command.Parameters.AddWithValue("@id", accountId);
            return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
        }

        public async Task UpdateCustomerAccountMobileAsync(
            int customerId,
            string mobileNumber,
            CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                "UPDATE `CinemaAccounts` SET `MobileNumber` = @mobile WHERE `CustomerId` = @customerId",
                connection);
            command.Parameters.AddWithValue("@mobile", mobileNumber);
            command.Parameters.AddWithValue("@customerId", customerId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<Auditorium>> GetAuditoriumsAsync(CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                "SELECT `Id`, `Name`, `Rows`, `SeatsPerRow`, `IsActive` FROM `Auditoriums` ORDER BY `Name`",
                connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var result = new List<Auditorium>();
            while (await reader.ReadAsync(cancellationToken))
            {
                result.Add(new Auditorium(reader.GetInt32("Id"), reader.GetString("Name"),
                    reader.GetInt32("Rows"), reader.GetInt32("SeatsPerRow"), reader.GetBoolean("IsActive")));
            }
            return result;
        }

        public async Task<bool> CreateAuditoriumAsync(
            string name, int rows, int seatsPerRow, CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                "INSERT INTO `Auditoriums` (`Name`, `Rows`, `SeatsPerRow`) VALUES (@name, @rows, @seats)",
                connection);
            command.Parameters.AddWithValue("@name", name.Trim());
            command.Parameters.AddWithValue("@rows", rows);
            command.Parameters.AddWithValue("@seats", seatsPerRow);
            try
            {
                await command.ExecuteNonQueryAsync(cancellationToken);
                return true;
            }
            catch (MySqlException exception) when (exception.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
            {
                return false;
            }
        }

        public async Task<AdminDashboardViewModel> GetDashboardAsync(CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenConnectionAsync(cancellationToken);
            await using var command = new MySqlCommand(
                """
                SELECT
                    (SELECT COUNT(*) FROM `Customers`) AS `CustomerCount`,
                    (SELECT COUNT(*) FROM `CinemaAccounts` WHERE `Role` = 'Counter' AND `IsActive` = TRUE) AS `CounterCount`,
                    (SELECT COUNT(*) FROM `Auditoriums` WHERE `IsActive` = TRUE) AS `AuditoriumCount`,
                    (SELECT COUNT(*) FROM `TicketPaymentDetails` WHERE `Status` IN ('Paid', 'Free', 'CounterCash', 'CounterOnline')) AS `TicketCount`,
                    (SELECT COALESCE(SUM(b.`Total`), 0)
                     FROM `TicketPaymentDetails` p JOIN `TicketBookings` b ON b.`Id` = p.`BookingId`
                     WHERE p.`PaidAtUtc` IS NOT NULL AND b.`Total` > 0) AS `AmountReceived`
                """, connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The admin dashboard could not be loaded.");
            }
            return new AdminDashboardViewModel(reader.GetInt32("CustomerCount"), reader.GetInt32("CounterCount"),
                reader.GetInt32("AuditoriumCount"), reader.GetInt32("TicketCount"), reader.GetDecimal("AmountReceived"));
        }

        private static async Task<bool> UsernameExistsAsync(
            MySqlConnection connection, MySqlTransaction? transaction, string username, CancellationToken cancellationToken)
        {
            await using var command = new MySqlCommand(
                "SELECT EXISTS(SELECT 1 FROM `CinemaAccounts` WHERE LOWER(`Username`) = LOWER(@username))",
                connection, transaction);
            command.Parameters.AddWithValue("@username", username.Trim());
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken)) != 0;
        }

        private static RegisteredAccount ReadAccount(MySqlDataReader reader) => new(
            reader.GetInt32("Id"), reader.GetString("Username"), reader.GetString("DisplayName"),
            reader.GetString("Role"),
            reader.IsDBNull(reader.GetOrdinal("CustomerId")) ? null : reader.GetInt32("CustomerId"),
            reader.IsDBNull(reader.GetOrdinal("MobileNumber")) ? null : reader.GetString("MobileNumber"),
            reader.GetString("PasswordHash"), reader.GetBoolean("CanBook"), reader.GetBoolean("CanCancel"),
            reader.GetBoolean("IsActive"));

        private static async Task EnsureColumnAsync(
            MySqlConnection connection, string table, string column, string definition, CancellationToken cancellationToken)
        {
            await using var check = new MySqlCommand(
                """
                SELECT COUNT(*) FROM information_schema.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @table AND COLUMN_NAME = @column
                """, connection);
            check.Parameters.AddWithValue("@table", table);
            check.Parameters.AddWithValue("@column", column);
            if (Convert.ToInt32(await check.ExecuteScalarAsync(cancellationToken)) == 0)
            {
                await using var add = new MySqlCommand($"ALTER TABLE `{table}` ADD COLUMN `{column}` {definition}", connection);
                await add.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        private async Task<MySqlConnection> OpenConnectionAsync(CancellationToken cancellationToken)
        {
            var connection = new MySqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
    }
}
