namespace CoffeeShop.Contracts;

/// <summary>Names the Kafka topic an integration event is published to.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class TopicAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}
