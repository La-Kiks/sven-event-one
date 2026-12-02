using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.WebUtilities;

namespace SportsReservationAPI.Tests;

// Stands in for the Mailgun HTTP API behind MailService (see CustomWebApplicationFactory).
// Every message is recorded. A message is delivered (200) unless its recipient address
// contains FailMarker, which simulates a Mailgun outage (500) for that address, or a
// test has set Refuse and it returns true for the address and subject.
public class FakeMailgun
{
    public const string FailMarker = "mailfail";

    // Extra failure rule (address, subject) for one test; set it back to null afterwards.
    public Func<string, string, bool>? Refuse { get; set; }

    private readonly ConcurrentQueue<FakeMail> _mails = new();

    public IReadOnlyList<FakeMail> Mails => _mails.ToList();

    // Address that the fake refuses, for tests of the failure path.
    public static string FailingEmail(string label) => $"{FailMarker}-{label}-{Guid.NewGuid():N}@example.com";

    public HttpMessageHandler CreateHandler() => new Handler(this);

    private sealed class Handler : HttpMessageHandler
    {
        private readonly FakeMailgun _owner;

        public Handler(FakeMailgun owner) => _owner = owner;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
            var to = form["to"].ToString();
            // MailService sends "Name <address>".
            var start = to.LastIndexOf('<');
            var email = start >= 0 ? to[(start + 1)..].TrimEnd('>') : to;
            var subject = form["subject"].ToString();
            var delivered = !email.Contains(FailMarker, StringComparison.OrdinalIgnoreCase)
                && !(_owner.Refuse?.Invoke(email, subject) ?? false);

            _owner._mails.Enqueue(new FakeMail(email, subject, form["text"].ToString(), form["html"].ToString(), delivered));

            return delivered
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"message\":\"Queued. Thank you.\"}") }
                : new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{\"message\":\"fake outage\"}") };
        }
    }
}

public record FakeMail(string To, string Subject, string Text, string Html, bool Delivered);
