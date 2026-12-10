using System;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Codebase;

internal static class Program
{
    private static int checks;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        checks++;
    }

    private static int Main()
    {
        try
        {
            Check(!SystemFunc.GetHasFallen(null) && !SystemFunc.GetHasSlipped(null), "Missing bodies must be safe.");
            var body = new PlayerBody();
            Check(!SystemFunc.GetHasFallen(body) && !SystemFunc.GetHasSlipped(body), "A standing body was marked down.");
            body.HasSlipped = true;
            Check(SystemFunc.GetHasSlipped(body) && !SystemFunc.GetHasFallen(body), "The initial slip was missed.");
            body.HasSlipped = false;
            body.HasFallen = true;
            Check(SystemFunc.GetHasFallen(body), "The fallen property was missed when slipping ended; hit suppression would reset early.");
            Check(SystemFunc.GetHasFallen(body) || SystemFunc.GetHasSlipped(body), "A fully fallen player must still be down.");
            body.HasFallen = false;
            body.HasSlipped = true;
            Check(SystemFunc.GetHasFallen(body) || SystemFunc.GetHasSlipped(body), "A repeat tackle must keep the player down.");
            body.HasSlipped = false;
            body.HasFallen = true;
            Check(SystemFunc.GetHasFallen(body), "A repeated fall was missed.");
            body.HasFallen = false;
            Check(!SystemFunc.GetHasFallen(body) && !SystemFunc.GetHasSlipped(body), "Standing up did not clear the down state.");

            string managed = Environment.GetEnvironmentVariable("PUCK_MANAGED_DIR") ??
                @"C:\Program Files (x86)\Steam\steamapps\common\Puck\Puck_Data\Managed";
            using var stream = File.OpenRead(Path.Combine(managed, "Puck.dll"));
            using var pe = new PEReader(stream);
            MetadataReader metadata = pe.GetMetadataReader();
            TypeDefinition type = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition)
                .Single(t => metadata.GetString(t.Name) == "PlayerBody");
            Check(type.GetProperties().Select(metadata.GetPropertyDefinition).Any(p =>
                metadata.GetString(p.Name) == "HasFallen" && !p.GetAccessors().Getter.IsNil), "Installed PlayerBody.HasFallen property changed.");
            Check(type.GetFields().Select(metadata.GetFieldDefinition).Any(f =>
                metadata.GetString(f.Name) == "HasSlipped"), "Installed PlayerBody.HasSlipped field changed.");
            Console.WriteLine($"PASS: {checks} hit-state checks using production SystemFunc and installed Puck bindings.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }
}
