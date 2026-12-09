using CoffeeShop.Web.Shared;

namespace CoffeeShop.Admin.Forms;

/// <summary>
/// Field errors of a form, keyed like the server's validation problem (<c>name</c>, <c>sizes[1].price</c>), so the
/// client's own checks and the server's answer land on the same fields.
/// </summary>
public sealed class FormErrors
{
    private readonly Dictionary<string, string> _errors = new(StringComparer.OrdinalIgnoreCase);

    public bool Any => _errors.Count > 0;

    public IReadOnlyDictionary<string, string> All => _errors;

    /// <summary>The message for a field, or null.</summary>
    public string? this[string field] => _errors.GetValueOrDefault(field);

    public bool Has(string field) => _errors.ContainsKey(field);

    public void Add(string field, string message) => _errors.TryAdd(field, message);

    public void Clear() => _errors.Clear();

    /// <summary>Takes the server's field errors; true when there were any.</summary>
    public bool From(ApiException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        foreach (var (field, messages) in error.Errors)
        {
            if (messages.Length > 0)
            {
                _errors[field] = messages[0];
            }
        }

        return error.Errors.Count > 0;
    }
}
