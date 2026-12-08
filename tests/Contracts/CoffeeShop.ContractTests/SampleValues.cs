using System.Collections;
using System.Reflection;

namespace CoffeeShop.ContractTests;

/// <summary>Builds an instance of any contract record with non-default values in every field.</summary>
internal static class SampleValues
{
    public static object Create(Type type, int depth = 0)
    {
        var underlying = Nullable.GetUnderlyingType(type);
        if (underlying is not null)
        {
            return Create(underlying, depth);
        }

        if (type == typeof(string)) return "sample";
        if (type == typeof(Guid)) return Guid.CreateVersion7();
        if (type == typeof(int)) return 3;
        if (type == typeof(long)) return 7L;
        if (type == typeof(decimal)) return 12.34m;
        if (type == typeof(bool)) return true;
        if (type == typeof(DateTimeOffset)) return new DateTimeOffset(2026, 12, 7, 15, 30, 0, TimeSpan.Zero);
        if (type == typeof(DateOnly)) return new DateOnly(2026, 12, 1);
        if (type == typeof(TimeOnly)) return new TimeOnly(5, 0);
        if (type.IsEnum) return Enum.GetValues(type).GetValue(Enum.GetValues(type).Length - 1)!;

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
        {
            var element = type.GetGenericArguments()[0];
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(element))!;
            list.Add(Create(element, depth + 1));
            return list;
        }

        var constructor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        var instance = constructor.Invoke([.. constructor.GetParameters().Select(p => Create(p.ParameterType, depth + 1))]);
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetCustomAttribute<System.Runtime.CompilerServices.RequiredMemberAttribute>() is not null
                || p.Name == "StoreId"))
        {
            property.SetValue(instance, Create(property.PropertyType, depth + 1));
        }

        return instance;
    }
}
