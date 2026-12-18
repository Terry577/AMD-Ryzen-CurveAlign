// SPDX-License-Identifier: GPL-3.0-only
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;

// Read PE metadata without loading, invoking, or deserializing a target assembly.
if (args.Length != 1)
    throw new ArgumentException("Specify one component directory.");
var result = new SortedDictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);
foreach (var file in Directory.EnumerateFiles(args[0], "*.dll", SearchOption.AllDirectories))
{
    using var pe = new PEReader(File.OpenRead(file));
    if (!pe.HasMetadata)
        continue;
    var md = pe.GetMetadataReader();
    if (Path.GetFileName(file) == "ryzen-smu-cli.dll")
    {
        var protocol = md.GetAssemblyDefinition().Version.ToString(3);
        var informational = md.CustomAttributes
            .Select(h => md.GetCustomAttribute(h))
            .Where(attr => attr.Constructor.Kind == HandleKind.MemberReference)
            .Where(attr =>
            {
                var parent = md.GetMemberReference((MemberReferenceHandle)attr.Constructor).Parent;
                return parent.Kind == HandleKind.TypeReference &&
                    md.GetString(md.GetTypeReference((TypeReferenceHandle)parent).Name) ==
                        "AssemblyInformationalVersionAttribute";
            })
            .Single();
        var blob = md.GetBlobReader(informational.Value);
        if (blob.ReadUInt16() != 1 || protocol != "0.5.0" ||
            blob.ReadSerializedString() != protocol + "+curvealign.1")
            throw new InvalidDataException("The CLI version must match the hardware probe protocol.");
    }
    foreach (var handle in md.AssemblyReferences)
    {
        var reference = md.GetString(md.GetAssemblyReference(handle).Name);
        if (reference.StartsWith("Mono.Posix", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Unexpected dependency on {reference} in {file}");
    }
    var id = Path.GetRelativePath(args[0], file).Replace('\\', '/');
    var resources = new SortedDictionary<string, string>(StringComparer.Ordinal);
    result.Add(id, resources);
    foreach (var handle in md.ManifestResources)
    {
        var resource = md.GetManifestResource(handle);
        if (!resource.Implementation.IsNil)
            continue;
        var name = md.GetString(resource.Name);
        var baseRva = pe.PEHeaders.CorHeader!.ResourcesDirectory.RelativeVirtualAddress;
        var data = pe.GetSectionData(checked(baseRva + (int)resource.Offset)).GetReader();
        var bytes = data.ReadBytes(data.ReadInt32());
        resources.Add(name, Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }
}
Console.WriteLine(JsonSerializer.Serialize(result));
