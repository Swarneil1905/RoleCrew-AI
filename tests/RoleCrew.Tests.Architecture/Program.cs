using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

if (args.Length < 2)
{
    Console.Error.WriteLine("Expected an assembly path, project name and allowed project references.");
    return 2;
}

var project = args[1];
var allowed = args.Skip(2).ToHashSet(StringComparer.OrdinalIgnoreCase);
using var file = File.OpenRead(args[0]);
using var image = new PEReader(file);
var metadata = image.GetMetadataReader();
var errors = new SortedSet<string>();
// IAgentRuntime.Kind exposes Domain.RuntimeKind to every adapter implementation.
var adapter = project is "RoleCrew.Runtimes.Model" or "RoleCrew.Runtimes.Codex" or "RoleCrew.Runtimes.Acp" or "RoleCrew.Runtimes.Fake";
var domainTypes = metadata.TypeReferences.Select(handle => metadata.GetTypeReference(handle))
    .Where(type => type.ResolutionScope.Kind == HandleKind.AssemblyReference &&
        metadata.GetString(metadata.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope).Name) == "RoleCrew.Domain")
    .ToArray();
var contractKindOnly = adapter && domainTypes.Length > 0 && domainTypes.All(type =>
    metadata.GetString(type.Namespace) == "RoleCrew.Domain" && metadata.GetString(type.Name) == "RuntimeKind");
foreach (var handle in metadata.AssemblyReferences)
{
    var reference = metadata.GetString(metadata.GetAssemblyReference(handle).Name);
    if ((reference.StartsWith("RoleCrew.", StringComparison.OrdinalIgnoreCase) ||
         reference.Equals("rolecrew-mcp", StringComparison.OrdinalIgnoreCase)) && !allowed.Contains(reference) &&
        !(reference == "RoleCrew.Domain" && contractKindOnly))
        errors.Add($"RCARCH007: {project} uses {reference} outside its allowed project references.");
}

if (project == "RoleCrew.Domain")
{
    foreach (var handle in metadata.TypeReferences)
    {
        var type = metadata.GetTypeReference(handle);
        var ns = metadata.GetString(type.Namespace);
        var name = metadata.GetString(type.Name);
        if (ns == "System.IO" || ns.StartsWith("System.IO.", StringComparison.Ordinal) ||
            ns == "System.Net" || ns.StartsWith("System.Net.", StringComparison.Ordinal) ||
            (ns == "System.Diagnostics" && name.StartsWith("Process", StringComparison.Ordinal)) ||
            (ns == "System" && name == "Console"))
            errors.Add($"RCARCH006: {project} uses {ns}.{name}. Move I/O to an infrastructure project.");
    }
}
foreach (var error in errors) Console.Error.WriteLine($"{project}: error {error}");
return errors.Count == 0 ? 0 : 1;
