using Microsoft.EntityFrameworkCore;
using PanagyurishteProblemi.Data;
using PanagyurishteProblemi.Services;

namespace PanagyurishteProblemi
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // Add services to the container.
            builder.Services.AddRazorPages();

            // База данни (SQLite - един файл, не изисква инсталация)
            builder.Services.AddDbContext<AppDbContext>(options =>
                options.UseSqlite(builder.Configuration.GetConnectionString("Default")));

            // Изпращане на отговори към потребителите по имейл
            builder.Services.AddScoped<EmailService>();

            // Сесия - използва се за простия вход в админ панела
            builder.Services.AddDistributedMemoryCache();
            builder.Services.AddSession(options =>
            {
                options.IdleTimeout = TimeSpan.FromHours(2);
                options.Cookie.HttpOnly = true;
                options.Cookie.IsEssential = true;
            });

            var app = builder.Build();

            // Създава базата и таблицата при първо стартиране
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                db.Database.EnsureCreated();

                // Старата база няма новите колони - добавяме ги, без да губим сигналите
                UpgradeSignalsTable(db);
                FillMissingCodes(db);
            }

            // Configure the HTTP request pipeline.
            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Error");
                // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
                app.UseHsts();
            }

            app.UseHttpsRedirection();
            app.UseStaticFiles();

            app.UseRouting();

            app.UseSession();
            app.UseAuthorization();

            app.MapRazorPages();

            app.Run();
        }

        // Добавя липсващите колони в таблицата Signals (EnsureCreated не променя вече съществуваща таблица)
        private static void UpgradeSignalsTable(AppDbContext db)
        {
            var connection = db.Database.GetDbConnection();
            connection.Open();
            try
            {
                var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText = "PRAGMA table_info(Signals);";
                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        existing.Add(reader.GetString(1));
                    }
                }

                var columns = new (string Name, string Definition)[]
                {
                    ("Code", "TEXT NOT NULL DEFAULT ''"),
                    ("ReporterName", "TEXT NOT NULL DEFAULT ''"),
                    ("ReporterPhone", "TEXT NOT NULL DEFAULT ''"),
                    ("ReporterEmail", "TEXT NOT NULL DEFAULT ''"),
                    ("IsPriority", "INTEGER NOT NULL DEFAULT 0"),
                    ("AdminReply", "TEXT NULL"),
                    ("RepliedAt", "TEXT NULL")
                };

                foreach (var (name, definition) in columns)
                {
                    if (existing.Contains(name)) continue;

                    using var alter = connection.CreateCommand();
                    alter.CommandText = $"ALTER TABLE Signals ADD COLUMN {name} {definition};";
                    alter.ExecuteNonQuery();
                }
            }
            finally
            {
                connection.Close();
            }
        }

        // Дава код на старите сигнали, които още нямат такъв
        private static void FillMissingCodes(AppDbContext db)
        {
            var missing = db.Signals.Where(s => s.Code == "").ToList();
            if (missing.Count == 0) return;

            var used = new HashSet<string>(db.Signals.Where(s => s.Code != "").Select(s => s.Code));
            foreach (var signal in missing)
            {
                signal.Code = SignalCodeGenerator.Generate(used.Contains);
                used.Add(signal.Code);
            }
            db.SaveChanges();
        }
    }
}
