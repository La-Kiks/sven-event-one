using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SportsReservationAPI.Models;
using SportsReservationAPI.Services;

namespace SportsReservationAPI.Tests;

// Boots the real app (Program.cs). The test container's own env vars
// (RESERVATION_DB_SERVER=test-database, etc. — see docker-compose.yml's
// `tests` service) already point Program.cs at the dedicated test database.
// Program.cs's own startup logic (migrate, then dev-admin-seed) runs unmodified
// against that database. The only override: MailService talks to FakeMailgun
// instead of the real Mailgun API, so tests can see who was emailed what.
public class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    public FakeMailgun Mailgun { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services =>
        {
            services.PostConfigure<ApiSettings>(settings =>
            {
                settings.Mail.ApiKey = "test-key";
                settings.Mail.Domain = "mail.test";
                settings.Mail.BaseUrl = "http://fake-mailgun.test";
                settings.Mail.FromAddress = "noreply@mail.test";
            });
            services.AddHttpClient<MailService>()
                .ConfigurePrimaryHttpMessageHandler(() => Mailgun.CreateHandler());
        });
    }
}
