using System.Collections.Concurrent;
using Azure;
using Azure.Communication.Email;
using Azure.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Payments.Features.Receipts;

/// <summary>Options of section <c>Email</c>: the Communication Services endpoint and the sender address (Bicep).</summary>
internal sealed class EmailOptions
{
    public const string SectionName = "Email";

    public Uri? Endpoint { get; set; }

    /// <summary>E.g. <c>DoNotReply@&lt;guid&gt;.azurecomm.net</c>.</summary>
    public string? Sender { get; set; }
}

/// <summary>An email with the receipt PDF. The address is used for this send only: never stored, logged or published.</summary>
internal sealed record ReceiptEmail(string To, string Subject, string Text, string FileName, byte[] Pdf);

internal interface IReceiptEmailSender
{
    Task SendAsync(ReceiptEmail email, CancellationToken ct);
}

/// <summary>Azure Communication Services Email with the host's managed identity; waits until ACS accepted the message.</summary>
internal sealed class AcsReceiptEmailSender(IOptions<EmailOptions> options) : IReceiptEmailSender
{
    private readonly EmailClient _client = new(options.Value.Endpoint!, new DefaultAzureCredential());

    public async Task SendAsync(ReceiptEmail email, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(email);
        var message = new EmailMessage(options.Value.Sender!, email.To, new EmailContent(email.Subject) { PlainText = email.Text });
        message.Attachments.Add(new EmailAttachment(email.FileName, "application/pdf", new BinaryData(email.Pdf)));
        await _client.SendAsync(WaitUntil.Started, message, ct);
    }
}

/// <summary>
/// No email service configured (local runs, tests): keeps the messages in memory and logs the file name only.
/// </summary>
internal sealed partial class InMemoryReceiptEmailSender(ILogger<InMemoryReceiptEmailSender> logger) : IReceiptEmailSender
{
    public ConcurrentQueue<ReceiptEmail> Sent { get; } = new();

    public Task SendAsync(ReceiptEmail email, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(email);
        Sent.Enqueue(email);
        LogKept(logger, email.FileName);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "No email service: receipt {FileName} kept in memory")]
    private static partial void LogKept(ILogger logger, string fileName);
}
