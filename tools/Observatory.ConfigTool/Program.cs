using Observatory.Api.Modules.Ingestion;

if (args.Length != 1)
{
    Console.Error.WriteLine(
        "Usage: dotnet run --project tools/Observatory.ConfigTool -- <output-file>");
    return 2;
}

CollectorTenant[] tenants =
[
    new(
        "2",
        "t_demo_commerce",
        15),
    new(
        "1",
        "t_platform",
        100),
];

var yaml = new CollectorConfigRenderer().Render(tenants);
var output = Path.GetFullPath(args[0]);
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
await File.WriteAllTextAsync(output, yaml, new System.Text.UTF8Encoding(false));
Console.WriteLine(output);
return 0;
