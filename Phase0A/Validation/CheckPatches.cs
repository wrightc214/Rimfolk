#:property PublishAot=false
#:package System.Reflection.MetadataLoadContext@10.0.0

using System.Reflection;

const BindingFlags members = BindingFlags.Public | BindingFlags.NonPublic |
    BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

string[] runtime = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
string[] paths = runtime.Concat(Directory.GetFiles(args[0], "*.dll")).Append(args[1]).Append(args[2]).ToArray();
using var metadata = new MetadataLoadContext(new PathAssemblyResolver(paths), "System.Private.CoreLib");
Assembly mod = metadata.LoadFromAssemblyPath(args[2]);
Assembly harmony = metadata.LoadFromAssemblyPath(args[1]);
string? informationalVersion = (string?)mod.GetCustomAttributesData()
    .Single(attribute => attribute.AttributeType.FullName == "System.Reflection.AssemblyInformationalVersionAttribute")
    .ConstructorArguments[0].Value;
if (informationalVersion?.EndsWith("+" + args[3], StringComparison.Ordinal) != true)
    throw new InvalidOperationException("The mod assembly build ID does not match the packaging commit.");
Console.WriteLine($"Panel build ID verified: {args[3][..12]}");

var getterKind = harmony.GetType("HarmonyLib.MethodType", throwOnError: true)!
    .GetField("Getter")!.GetRawConstantValue();

int count = 0;
var phase0AControls = new HashSet<string>
{
    "ButtonVisibility", "ButtonActivation", "MainTab", "DesignatorSelection", "DesignatorInput",
    "SelectedObjectCommands", "PawnCommands", "PawnDraftCommands", "DesignatorCommands",
    "MapOrders", "ContextOrders", "MechanitorContextOrders", "RitualContextOrders",
    "ManualWorkPriority", "ManualWorkAssignment", "AutonomousWorkCache", "TargetingInput",
    "TargetedOrders", "WorldOrders", "InspectionTabs", "WorldInspectionTabs", "GearControl",
    "GearColonistControl", "GearDrop", "GearIngest", "HealthOperations"
};
foreach (Type patch in mod.GetTypes())
{
    var attribute = patch.GetCustomAttributesData()
        .SingleOrDefault(attr => attr.AttributeType.FullName == "HarmonyLib.HarmonyPatch");
    if (attribute == null)
        continue;

    var target = (Type)attribute.ConstructorArguments[0].Value!;
    string name = (string)attribute.ConstructorArguments[1].Value!;
    if (attribute.ConstructorArguments.Count == 3 && Equals(attribute.ConstructorArguments[2].Value, getterKind))
        name = "get_" + name;
    MethodInfo original = target.GetMethods(members).Single(method => method.Name == name);
    var hooks = patch.GetMethods(members)
        .Where(method => method.Name is "Prefix" or "Postfix" or "Finalizer").ToArray();
    if (hooks.Length == 0)
        throw new InvalidOperationException($"{patch.Name} has no validation hook.");

    Type? state = hooks.SingleOrDefault(method => method.Name == "Prefix")?.GetParameters()
        .SingleOrDefault(parameter => parameter.Name == "__state" && parameter.IsOut)?.ParameterType;
    foreach (MethodInfo hook in hooks)
    foreach (ParameterInfo parameter in hook.GetParameters())
    {
        string key = parameter.Name!;
        Type? expected = key switch
        {
            "__result" => original.ReturnType,
            "__state" => state,
            "__instance" when !original.IsStatic => target,
            _ when key.StartsWith("___") => target.GetField(key[3..], members)?.FieldType,
            _ => original.GetParameters().SingleOrDefault(argument => argument.Name == key)?.ParameterType
        };
        if (ElementType(expected) != ElementType(parameter.ParameterType))
            throw new InvalidOperationException($"{patch.Name}.{key} does not bind to {target.FullName}.{name}");
    }

    Console.WriteLine($"Binding verified: {target.FullName}.{name}");
    if (patch.DeclaringType?.FullName == "Rimfolk.Phase0A.ControlPatches")
        phase0AControls.Remove(patch.Name);
    count++;
}

if (phase0AControls.Count != 0)
    throw new InvalidOperationException($"Phase 0A control hooks missing: {string.Join(", ", phase0AControls)}");
if (count == 0)
    throw new InvalidOperationException("No Harmony patches were checked.");
Console.WriteLine($"Verified {count} Harmony bindings against RimWorld reference metadata.");

foreach (MethodInfo accessor in mod.GetTypes().SelectMany(type => type.GetMethods(members)))
{
    var attribute = accessor.GetCustomAttributesData()
        .SingleOrDefault(attr => attr.AttributeType.FullName == "System.Runtime.CompilerServices.UnsafeAccessorAttribute");
    if (attribute == null)
        continue;

    string targetName = (string)attribute.NamedArguments.Single(argument => argument.MemberName == "Name").TypedValue.Value!;
    var signature = accessor.GetParameters().Select(parameter => parameter.ParameterType).ToArray();
    Type owner = signature[0];
    var kind = attribute.ConstructorArguments[0];
    if (Equals(kind.Value, kind.ArgumentType.GetField("Field")!.GetRawConstantValue()))
    {
        FieldInfo? field = owner.GetField(targetName, members);
        if (field == null || field.IsStatic || field.FieldType != accessor.ReturnType.GetElementType())
            throw new InvalidOperationException($"{accessor.Name} does not bind to {owner.FullName}.{targetName}");

        Console.WriteLine($"Private API binding verified: {owner.FullName}.{targetName}");
        continue;
    }

    MethodInfo? target = owner.GetMethod(targetName, members, signature[1..]);
    if (target == null || target.IsStatic || target.ReturnType != accessor.ReturnType)
        throw new InvalidOperationException($"{accessor.Name} does not bind to {owner.FullName}.{targetName}");

    Console.WriteLine($"Private API binding verified: {owner.FullName}.{targetName}");
}

static Type? ElementType(Type? type) => type?.IsByRef == true ? type.GetElementType() : type;
