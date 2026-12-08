using System.Globalization;
using CoffeeShop.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// dlq-replay: list or republish messages from platform.dlq.v1. Runbook: docs/runbooks/dlq-replay.md.
// Kafka settings come from the usual configuration (Kafka__BootstrapServers, Kafka__Auth, AZURE_CLIENT_ID, ...).
const string Usage = """
    Usage: dlq-replay <list|replay> [options]
      --bootstrap <servers>   Kafka brokers (else Kafka__BootstrapServers)
      --id <ce_id>            only this message (repeatable)
      --from <utc time>       only messages dead-lettered at or after this time (ISO 8601)
      --to <utc time>         only messages dead-lettered before this time
      --group <module>        only messages that failed in this consumer group
      --to-origin             republish to the origin topic (all groups see it) instead of
                              the retry topic addressed to the failed group (default)
      --all                   replay: required when no filter is given
      --dry-run               replay: show what would be replayed, publish nothing
    """;

if (args.Length == 0 || args[0] is not ("list" or "replay"))
{
    Console.Error.WriteLine(Usage);
    return 2;
}

var command = args[0];
var ids = new HashSet<Guid>();
DateTimeOffset? from = null, to = null;
string? group = null, bootstrap = null;
bool toOrigin = false, all = false, dryRun = command == "list";
for (var i = 1; i < args.Length; i++)
{
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");
    switch (args[i])
    {
        case "--id": ids.Add(Guid.Parse(Next())); break;
        case "--from": from = DateTimeOffset.Parse(Next(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal); break;
        case "--to": to = DateTimeOffset.Parse(Next(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal); break;
        case "--group": group = Next(); break;
        case "--bootstrap": bootstrap = Next(); break;
        case "--to-origin": toOrigin = true; break;
        case "--all": all = true; break;
        case "--dry-run": dryRun = true; break;
        default:
            Console.Error.WriteLine($"Unknown option {args[i]}.\n{Usage}");
            return 2;
    }
}

var filter = new DeadLetterFilter { MessageIds = ids, From = from, To = to, Group = group };
if (command == "replay" && !dryRun && filter.IsEmpty && !all)
{
    Console.Error.WriteLine("Refusing to replay every dead letter: give a filter or --all.");
    return 2;
}

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ApplicationName = "dlq-replay", Args = [] });
if (bootstrap is not null)
{
    builder.Configuration.AddInMemoryCollection([new("Kafka:BootstrapServers", bootstrap)]);
}

builder.AddKafkaMessaging();
using var host = builder.Build();
using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };

var letters = await host.Services.GetRequiredService<DeadLetterReplayer>()
    .ReplayAsync(filter, toOrigin ? ReplayTarget.OriginTopic : ReplayTarget.FailedGroup, dryRun, cancel.Token);

foreach (var l in letters)
{
    Console.WriteLine($"{l.DeadLetteredAt:O}  {l.MessageId}  {l.Group,-14} {l.Type}  [{l.ErrorType}] {l.ErrorMessage}");
}

Console.WriteLine(dryRun
    ? $"{letters.Count} dead letter(s) match; nothing published."
    : $"{letters.Count} dead letter(s) replayed to {(toOrigin ? "their origin topics" : RetryHeaders.RetryTopic)}.");
return 0;
