using Microsoft.EntityFrameworkCore;
using ElmoSimulator.Database.Core;
using ElmoSimulator.Database.Entities;
using ElmoSimulator.Database.Repositories;
using Serilog;

namespace ElmoSimulator.Database.Services
{
    public interface IAccountService
    {
        AccountEntity? GetByUid(uint accountUid);
        AccountEntity? GetByEmail(string email);
        AccountEntity CreateAccount(string email, string passwordHash, bool isGuest, DateTime nowUtc);
        void UpdateLastLogin(AccountEntity account, DateTime nowUtc);
    }

    public sealed class AccountService(IAccountRepository accountRepository, ElmoSimulatorDbContext db) : IAccountService
    {
        public AccountEntity? GetByUid(uint accountUid)
        {
            return accountRepository.GetByUid(accountUid);
        }

        public AccountEntity? GetByEmail(string email)
        {
            return accountRepository.GetByEmail(email);
        }

        public AccountEntity CreateAccount(string email, string passwordHash, bool isGuest, DateTime nowUtc)
        {
            var account = new AccountEntity
            {
                Email = email,
                PasswordHash = passwordHash,
                IsGuest = isGuest,
                TimeCreated = nowUtc,
                TimeLastLogin = nowUtc,
                BackgroundId = 1001,
            };

            accountRepository.Add(account);
            accountRepository.SaveChanges();

            // A brand-new database gets its first account here, minutes after the installer ran. The
            // starter snapshot (P341) is what makes that account the documented starting state -- campaign
            // progress, 25 items, 698 stage records, tutorial group 9201 recorded -- instead of a client
            // that replays the tutorial. The snapshot is written for uid 1, which is this account.
            if (account.Uid == 1u) ApplyStarterSnapshot();

            return account;
        }

        /// <summary>
        /// Runs Data\starter-account.sql once, for the first account on a fresh database. Failure is
        /// logged and swallowed: an account that logs in with an empty inventory is better than a
        /// sign-in that throws.
        /// </summary>
        private void ApplyStarterSnapshot()
        {
            if (Environment.GetEnvironmentVariable("ELMO_STARTER_SNAPSHOT") == "0") return;

            try
            {
                string file = Path.Combine(AppContext.BaseDirectory, "Data", "starter-account.sql");
                if (!File.Exists(file))
                {
                    Log.Warning("Starter snapshot not found at {File}; uid 1 starts empty", file);
                    return;
                }

                // DbCommand, not ExecuteSqlRaw: EF treats a raw SQL string as a composite format string,
                // and the snapshot's JSON-ish seed data contains '{', which threw FormatException
                // ("Format item ends prematurely") and silently skipped the whole seed.
                System.Data.Common.DbConnection connection = db.Database.GetDbConnection();
                bool opened = connection.State != System.Data.ConnectionState.Open;
                if (opened) connection.Open();
                try
                {
                    using System.Data.Common.DbCommand command = connection.CreateCommand();
                    command.CommandText = File.ReadAllText(file);
                    command.CommandTimeout = 120;
                    command.ExecuteNonQuery();
                }
                finally
                {
                    if (opened) connection.Close();
                }

                Log.Information("Starter snapshot applied to uid 1");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Starter snapshot failed for uid 1");
            }
        }

        public void UpdateLastLogin(AccountEntity account, DateTime nowUtc)
        {
            account.TimeLastLogin = nowUtc;
            accountRepository.SaveChanges();
        }
    }
}
