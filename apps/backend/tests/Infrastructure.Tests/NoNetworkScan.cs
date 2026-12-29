using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace SessionInsights.Infrastructure.Tests;

/// <summary>
/// Finds every type a type refers to, from its metadata and from the IL of its methods, using only the base class library
/// (<c>MethodBody.GetILAsByteArray</c> and <c>Module.ResolveMember</c>). Proofs (b) and (c) of the "no network" criterion of #551 use it.
/// </summary>
/// <remarks>
/// Limit: it follows what a type itself names (its base type, interfaces, fields, signatures, locals, catch types and the operand of every
/// call, field access, token or type instruction in its method bodies). It does not follow a call into the body of another type, so a
/// call into a reader or any other namespace is not scanned from here. That is why proof (a) also runs in the composed host.
/// </remarks>
internal static class NoNetworkScan
{
    public const string SnapshotsApplication = "SessionInsights.Application.Snapshots";
    public const string SnapshotsInfrastructure = "SessionInsights.Infrastructure.Snapshots";
    public const string ConsentInfrastructure = "SessionInsights.Infrastructure.Consent";
    public const string UsageHistoryApplication = "SessionInsights.Application.UsageHistory";

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(OpCode))
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => o.Value);

    private const BindingFlags AllDeclared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>Every type of the assembly, including nested and compiler-generated ones, in the given namespaces (a nested type counts as its outer type's namespace).</summary>
    public static IEnumerable<Type> TypesIn(Assembly assembly, params string[] namespaces) =>
        assembly.GetTypes().Where(t => t.Namespace is { } ns && namespaces.Contains(ns, StringComparer.Ordinal));

    public static IEnumerable<Type> AllTypes(Assembly assembly) => assembly.GetTypes();

    /// <summary>True for a member of <c>System.Net</c> (and below), a <c>System.Diagnostics.Process*</c> type, or the process runner of the app.</summary>
    public static bool IsNetworkOrProcess(Type type) =>
        type.Namespace is { } ns && (ns == "System.Net" || ns.StartsWith("System.Net.", StringComparison.Ordinal))
        || type.FullName is { } name && name.StartsWith("System.Diagnostics.Process", StringComparison.Ordinal)
        || IsProcessRunner(type);

    public static bool IsProcessRunner(Type type) => type.Name == "IProcessRunner";

    /// <summary>
    /// True for every way to start a process: the runner interface, the concrete <c>ProcessRunner</c> (so <c>new ProcessRunner()</c>
    /// counts) and a <c>System.Diagnostics.Process*</c> type.
    /// </summary>
    public static bool IsProcessStart(Type type) =>
        IsProcessRunner(type)
        || type.FullName == "SessionInsights.Infrastructure.Reports.ProcessRunner"
        || type.FullName is { } name && name.StartsWith("System.Diagnostics.Process", StringComparison.Ordinal);

    /// <summary>The type a generated nested type (an <c>async</c> state machine or a lambda class) was written in; any other type itself.</summary>
    public static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } outer && type.Name.Contains('<', StringComparison.Ordinal))
        {
            type = outer;
        }

        return type;
    }

    /// <summary>Every method and constructor the method bodies of <paramref name="type"/> call or take a pointer to, generic ones with their type arguments.</summary>
    public static IReadOnlyList<MethodBase> CalledMethods(Type type)
    {
        var found = new List<MethodBase>();
        foreach (var method in type.GetMethods(AllDeclared).Cast<MethodBase>().Concat(type.GetConstructors(AllDeclared)))
        {
            ScanBody(type, method, _ => { }, found.Add);
        }

        return found;
    }

    /// <summary>
    /// The types that name the process runner and also name a type of the Snapshots or Consent namespaces. The DI composition root is
    /// left out by name: it registers both and calls neither.
    /// </summary>
    public static IReadOnlyList<string> ProcessRunnerUsersTouchingSnapshots(IEnumerable<Type> types)
    {
        string[] namespaces = [SnapshotsApplication, SnapshotsInfrastructure, ConsentInfrastructure, UsageHistoryApplication];
        return types
            .Where(t => !(t.FullName ?? "").StartsWith("SessionInsights.Infrastructure.DependencyInjection", StringComparison.Ordinal))
            .Select(t => (Type: t, Referenced: ReferencedTypes(t)))
            .Where(x => x.Referenced.Any(IsProcessRunner) && x.Referenced.Any(r => r.Namespace is { } ns && namespaces.Contains(ns, StringComparer.Ordinal)))
            .Select(x => x.Type.FullName!)
            .ToList();
    }

    /// <summary>Every type that <paramref name="type"/> names, with generic arguments and element types unpacked.</summary>
    public static IReadOnlySet<Type> ReferencedTypes(Type type)
    {
        var found = new HashSet<Type>();
        void Add(Type? t)
        {
            if (t is null)
            {
                return;
            }

            if (t.HasElementType)
            {
                Add(t.GetElementType());
                return;
            }

            if (t.IsGenericType && !t.IsGenericTypeDefinition)
            {
                Add(t.GetGenericTypeDefinition());
                foreach (var argument in t.GetGenericArguments())
                {
                    Add(argument);
                }

                return;
            }

            if (!t.IsGenericParameter)
            {
                found.Add(t);
            }
        }

        Add(type.BaseType);
        foreach (var contract in type.GetInterfaces())
        {
            Add(contract);
        }

        foreach (var field in type.GetFields(AllDeclared))
        {
            Add(field.FieldType);
        }

        foreach (var method in type.GetMethods(AllDeclared).Cast<MethodBase>().Concat(type.GetConstructors(AllDeclared)))
        {
            if (method is MethodInfo info)
            {
                Add(info.ReturnType);
            }

            foreach (var parameter in method.GetParameters())
            {
                Add(parameter.ParameterType);
            }

            ScanBody(type, method, Add);
        }

        return found;
    }

    private static void ScanBody(Type owner, MethodBase method, Action<Type?> add, Action<MethodBase>? call = null)
    {
        var body = method.GetMethodBody();
        if (body is null)
        {
            return;
        }

        foreach (var local in body.LocalVariables)
        {
            add(local.LocalType);
        }

        foreach (var clause in body.ExceptionHandlingClauses.Where(c => c.Flags == ExceptionHandlingClauseOptions.Clause))
        {
            add(clause.CatchType);
        }

        var il = body.GetILAsByteArray()!;
        var typeArguments = owner.IsGenericType ? owner.GetGenericArguments() : null;
        var methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
        var position = 0;
        while (position < il.Length)
        {
            var value = (short)il[position++];
            if (value == 0xFE)
            {
                value = (short)(0xFE00 | il[position++]);
            }

            var code = OpCodesByValue[value];
            var size = code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, position)),
                _ => 4,
            };

            if (code.OperandType is OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType or OperandType.InlineTok)
            {
                var member = method.Module.ResolveMember(BitConverter.ToInt32(il, position), typeArguments, methodArguments);
                switch (member)
                {
                    case Type type:
                        add(type);
                        break;
                    case FieldInfo field:
                        add(field.DeclaringType);
                        add(field.FieldType);
                        break;
                    case MethodBase called:
                        call?.Invoke(called);
                        add(called.DeclaringType);
                        if (called is MethodInfo calledInfo)
                        {
                            add(calledInfo.ReturnType);
                        }

                        foreach (var parameter in called.GetParameters())
                        {
                            add(parameter.ParameterType);
                        }

                        if (called.IsGenericMethod && !called.IsGenericMethodDefinition)
                        {
                            foreach (var argument in called.GetGenericArguments())
                            {
                                add(argument);
                            }
                        }

                        break;
                }
            }

            position += size;
        }
    }
}
