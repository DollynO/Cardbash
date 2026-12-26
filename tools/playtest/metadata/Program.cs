using System;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

using var file = File.OpenRead(args[0]);
using var image = new PEReader(file);
var reader = image.GetMetadataReader();
foreach (var handle in reader.AssemblyReferences)
    Console.WriteLine("reference " + reader.GetString(reader.GetAssemblyReference(handle).Name));
foreach (var handle in reader.TypeDefinitions)
{
    var type = reader.GetTypeDefinition(handle);
    Console.WriteLine(reader.GetString(type.Namespace) + "." + reader.GetString(type.Name));
}
