using System.Reflection;
using System.Text.RegularExpressions;

namespace CoffeeShop.ContractTests;

/// <summary>
/// Events carry a <c>customerId</c> only, never personal data (plan §10, T36 acceptance 5): no field of any event, or of
/// any type inside one, may be named like a contact detail or a person's name. Loyalty is the only module that stores
/// those, and it hands them out through <c>ILoyaltyQueries</c> alone.
/// </summary>
public sealed partial class PersonalDataTests
{
    /// <summary>
    /// Allowed on purpose: the shop's own address and phone (business data, printed on receipts), and the optional cup
    /// label the cashier types for a counter order (max 20 characters, chosen by the customer, not linked to a profile).
    /// </summary>
    private static readonly HashSet<string> Allowed = ["StoreSettingsChanged.Address", "StoreSettingsChanged.Phone", "OrderPlaced.TicketLabel"];

    [Theory]
    [MemberData(nameof(Contracts.EventTypeNames), MemberType = typeof(Contracts))]
    public void No_event_has_a_personal_data_field(string ceType)
    {
        var found = Fields(Contracts.ByName(ceType), []).Where(f => PersonalData().IsMatch(f.Name) && !Allowed.Contains(f.Path)).ToList();

        Assert.True(found.Count == 0, $"{ceType} carries personal data: {string.Join(", ", found.Select(f => f.Path))}");
    }

    [Fact]
    public void The_scan_catches_a_personal_data_field()
    {
        Assert.Contains(Fields(typeof(Leaky), []), f => PersonalData().IsMatch(f.Name));
    }

    private static IEnumerable<(string Name, string Path)> Fields(Type type, HashSet<Type> seen)
    {
        if (!seen.Add(type))
        {
            yield break;
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            yield return (property.Name, $"{type.Name}.{property.Name}");
            foreach (var inner in Inner(property.PropertyType))
            {
                foreach (var field in Fields(inner, seen))
                {
                    yield return field;
                }
            }
        }
    }

    private static IEnumerable<Type> Inner(Type type)
    {
        var element = Nullable.GetUnderlyingType(type) ?? type;
        if (element.IsGenericType)
        {
            return element.GetGenericArguments().SelectMany(Inner);
        }

        return element.Namespace?.StartsWith("CoffeeShop.", StringComparison.Ordinal) == true && !element.IsEnum ? [element] : [];
    }

    [GeneratedRegex("(e?mail|phone|mobile|sms|first_?name|last_?name|full_?name|surname|customer_?name|address|birth|dob)", RegexOptions.IgnoreCase)]
    private static partial Regex PersonalData();

    private sealed record Leaky(Guid CustomerId, IReadOnlyList<LeakyContact> Contacts);

    private sealed record LeakyContact(string EmailAddress);
}
