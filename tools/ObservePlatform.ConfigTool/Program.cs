using ObservePlatform.Api.Modules.Ingestion;

if (args.Length != 1)
{
    Console.Error.WriteLine(
        "Usage: dotnet run --project tools/ObservePlatform.ConfigTool -- <output-file>");
    return 2;
}

CollectorTenant[] tenants =
[
    new(
        "10000000-0000-0000-0000-000000000001",
        "t_demo_commerce",
        15),
    new(
        "10000000-0000-0000-0000-000000000002",
        "t_platform",
        100),
];

var yaml = new CollectorConfigRenderer().Render(tenants);
var output = Path.GetFullPath(args[0]);
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
await File.WriteAllTextAsync(output, yaml, new System.Text.UTF8Encoding(false));
Console.WriteLine(output);
return 0;
