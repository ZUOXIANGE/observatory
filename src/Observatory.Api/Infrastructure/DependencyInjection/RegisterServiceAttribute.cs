namespace Observatory.Api.Infrastructure.DependencyInjection;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class RegisterSingletonAttribute : Attribute
{
}

[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class RegisterScopedAttribute : Attribute
{
}
