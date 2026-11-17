using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ElmoSimulator.Database.Core;
using ElmoSimulator.Database.Repositories;
using ElmoSimulator.Database.Services;
using Serilog;
using System.Reflection;

namespace ElmoSimulator.Database
{
    public static class DataExtensions
    {
        public static IServiceCollection AddDataLayer(
            this IServiceCollection services, IConfiguration config)
        {
            var connectionString = config.GetConnectionString("Postgres")
                ?? throw new InvalidOperationException("Connection string 'Postgres' not found.");

            PostgresDatabaseBootstrap.EnsureDatabaseExists(connectionString);

            services.AddDbContext<ElmoSimulatorDbContext>(opt =>
                opt.UseNpgsql(
                    connectionString,
                    npg => npg.MigrationsAssembly(typeof(ElmoSimulatorDbContext).Assembly.FullName))
                    .UseLazyLoadingProxies());

            RegisterRepositories(services, typeof(GunRepository).Assembly);
            services.AddScoped<IAccountService, AccountService>();
            services.AddScoped<IStageRecordService, StageRecordService>();

            var optionsBuilder = new DbContextOptionsBuilder<ElmoSimulatorDbContext>();
            optionsBuilder.UseNpgsql(
                connectionString,
                npg => npg.MigrationsAssembly(typeof(ElmoSimulatorDbContext).Assembly.FullName));
            using var db = new ElmoSimulatorDbContext(optionsBuilder.Options);
            db.Database.Migrate();

            return services;
        }

        private static void RegisterRepositories(
            IServiceCollection services,
            Assembly assembly)
        {
            var allTypes = assembly.GetTypes();
            var repositoryInterfaces = allTypes
                .Where(type => type.IsInterface)
                .Where(type => type.GetInterfaces().Any(IsRepositoryInterface));

            foreach (var repositoryInterface in repositoryInterfaces)
            {
                var implementation = allTypes.FirstOrDefault(type =>
                    type.IsClass
                    && !type.IsAbstract
                    && repositoryInterface.IsAssignableFrom(type));

                if (implementation is not null)
                {
                    services.TryAddScoped(repositoryInterface, implementation);
                    Log.Information("Registered Repository {RepositoryInterface} -> {Implementation}", repositoryInterface.Name, implementation.Name);
                }
            }
        }

        private static bool IsRepositoryInterface(Type type)
            => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IRepository<>);
    }
}
