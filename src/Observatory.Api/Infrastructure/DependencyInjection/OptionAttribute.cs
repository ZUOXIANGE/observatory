namespace Observatory.Api.Infrastructure.DependencyInjection;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class OptionAttribute(string? section = null) : Attribute
{
    public string? Section { get; } = section;
}
