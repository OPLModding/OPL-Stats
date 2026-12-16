using System;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

internal static class NativeBindings
{
    internal static void Verify()
    {
        string path = Environment.GetEnvironmentVariable("PUCK_MANAGED_DIR") ??
            @"C:\Program Files (x86)\Steam\steamapps\common\Puck\Puck_Data\Managed";
        using var stream = File.OpenRead(Path.Combine(path, "Puck.dll"));
        using var pe = new PEReader(stream);
        MetadataReader metadata = pe.GetMetadataReader();
        // Verify Harmony's name-based parameters and private-field injection
        // against the installed game without executing Unity outside the player.
        foreach (var binding in new[] {
            ("ShotTracker", "IsTracking", "puck"),
            ("ShotTracker", "HandleTouch", "puck,toucher,isStick"),
            ("ShotTracker", "HandleRelease", "puck,release"),
            ("ShotTracker", "HandlePassAttempted", "puck,passer"),
            ("ShotTracker", "HandleControlGained", "puck,controller"),
            ("ShotTracker", "HandleGoal", "puck,scorer"),
            ("ShotTracker", "Update", ""),
            ("ShotTracker", "Resolve", "puck"),
            ("ShotTracker", "ResolveAll", ""),
            ("ShotTracker", "Clear", ""),
            ("Puck", "OnCollisionEnter", "collision"),
            ("Puck", "OnContactEnded", "release"),
            ("CollisionReporter", "ReportExit", "other"),
            ("PuckStatistics", "HandleStickRelease", "puck,player,position,velocity"),
            ("PuckStatistics", "Dispose", ""),
            ("PuckStatistics", "HandleGoal", "puck,scorer"),
            ("MatchStatistics", "Begin", ""),
            ("MatchStatistics", "Clear", ""),
            ("MatchStatistics", "RecordGoal", "byTeam,scorer,primaryAssister,secondaryAssister") })
        {
            TypeDefinition type = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition)
                .Single(t => metadata.GetString(t.Name) == binding.Item1);
            MethodDefinition method = type.GetMethods().Select(metadata.GetMethodDefinition)
                .Single(m => metadata.GetString(m.Name) == binding.Item2);
            string parameters = string.Join(",", method.GetParameters().Select(metadata.GetParameter)
                .Where(p => p.SequenceNumber != 0).Select(p => metadata.GetString(p.Name)));
            if (parameters != binding.Item3)
                throw new InvalidOperationException($"Native binding changed: {binding.Item1}.{binding.Item2}({parameters})");
        }
        foreach (var fieldBinding in new[] { ("ShotTracker", "statistics"), ("PuckStatistics", "shots"), ("PuckStatistics", "statistics"), ("MatchStatistics", "Recorded"), ("MatchStatistics", "goalRecords") })
        {
            TypeDefinition type = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition)
                .Single(t => metadata.GetString(t.Name) == fieldBinding.Item1);
            if (!type.GetFields().Select(metadata.GetFieldDefinition).Any(f => metadata.GetString(f.Name) == fieldBinding.Item2))
                throw new InvalidOperationException($"Native field changed: {fieldBinding.Item1}.{fieldBinding.Item2}");
        }
        Console.WriteLine("PASS installed game bindings (19 methods, 5 fields)");
    }
}
