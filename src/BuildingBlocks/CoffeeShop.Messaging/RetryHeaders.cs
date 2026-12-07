namespace CoffeeShop.Messaging;

/// <summary>Headers added when a message goes to <c>platform.retry.v1</c> or <c>platform.dlq.v1</c>.</summary>
public static class RetryHeaders
{
    public const string RetryTopic = "platform.retry.v1";
    public const string DeadLetterTopic = "platform.dlq.v1";

    public const string OriginTopic = "x-origin-topic";
    public const string OriginPartition = "x-origin-partition";
    public const string OriginOffset = "x-origin-offset";
    public const string TargetGroup = "x-target-group";
    public const string Attempt = "x-attempt";
    public const string NotBefore = "x-not-before";
    public const string ErrorType = "x-error-type";
    public const string ErrorMessage = "x-error-message";
}
