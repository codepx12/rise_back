using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using DotNetEnv;
using System.Net;
using System.Net.Sockets;

namespace Rise.API.Data
{
    public class RiseDbContextFactory : IDesignTimeDbContextFactory<RiseDbContext>
    {
        public RiseDbContext CreateDbContext(string[] args)
        {
            // Charger le .env explicitement pour EF CLI
            Env.Load();

            var dbHost = Environment.GetEnvironmentVariable("DB_HOST");
            var dbPort = Environment.GetEnvironmentVariable("DB_PORT") ?? "5432";
            var dbName = Environment.GetEnvironmentVariable("DB_NAME");
            var dbUser = Environment.GetEnvironmentVariable("DB_USER");
            var dbPassword = Environment.GetEnvironmentVariable("DB_PASSWORD");

            if (string.IsNullOrEmpty(dbHost))
                throw new Exception("❌ DB_HOST non défini - vérifiez votre fichier .env");

            Console.WriteLine($"🔌 Tentative de connexion à: {dbHost}:{dbPort}/{dbName}");
            
            var connectionString =
                $"Host={dbHost};Port={dbPort};Database={dbName};Username={dbUser};Password={dbPassword};SSL Mode=Require;Trust Server Certificate=true;Timeout=60;Command Timeout=60";

            var optionsBuilder = new DbContextOptionsBuilder<RiseDbContext>();
            optionsBuilder.UseNpgsql(connectionString, npgsqlOptions =>
            {
                npgsqlOptions.EnableRetryOnFailure(
                    maxRetryCount: 5,
                    maxRetryDelay: TimeSpan.FromSeconds(10),
                    errorCodesToAdd: null
                );
                npgsqlOptions.CommandTimeout(60);
            });

            Console.WriteLine($"🔧 [EF CLI] Connexion DB configurée pour: {dbHost}:{dbPort}/{dbName}");

            return new RiseDbContext(optionsBuilder.Options);
        }
    }
}
