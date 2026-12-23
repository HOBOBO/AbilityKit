using System.Text;
using AbilityKit.Entitas.CodeGen.Model;

namespace AbilityKit.Entitas.CodeGen.Templating;

/// <summary>
/// 组件逐字段序列化模板：生成 {Ctx}ComponentSerialization.Write/Restore（BinaryWriter/BinaryReader）。
/// 覆盖集由 pin 策略决定；有限纯数据图逐字段展开，运行时引用仍由其业务 Provider 恢复。
/// 托管字典需显式 EntitasBlob，形状由 ModelBuilder 校验，不支持任意对象图。
/// </summary>
public static class SerializationTemplates
{
    private static readonly Dictionary<string, string> PrimitiveReaders = new(StringComparer.Ordinal)
    {
        ["bool"] = "ReadBoolean", ["byte"] = "ReadByte", ["sbyte"] = "ReadSByte", ["char"] = "ReadChar",
        ["decimal"] = "ReadDecimal", ["double"] = "ReadDouble", ["float"] = "ReadSingle", ["int"] = "ReadInt32",
        ["uint"] = "ReadUInt32", ["long"] = "ReadInt64", ["ulong"] = "ReadUInt64", ["short"] = "ReadInt16",
        ["ushort"] = "ReadUInt16", ["string"] = "ReadString",
    };

    /// <summary>框架定点/向量类型：生成器内置展开规则（写 raw/分量，读构造回来），字段形状由框架契约固定。</summary>
    public static readonly HashSet<string> KnownLeafTypes = new(StringComparer.Ordinal)
    {
        "AbilityKit.Core.Mathematics.Vec3",
        "AbilityKit.Core.Mathematics.Quat",
        "AbilityKit.Core.Mathematics.Transform3",
        "AbilityKit.Deterministic.Fixed64",
        "AbilityKit.Attributes.Core.AttributeId",
    };

    private static bool WriteKnownLeaf(string access, string t, StringBuilder sb, string indent)
    {
        if (t == "AbilityKit.Core.Mathematics.Vec3")
        {
            sb.Append(indent).Append("w.Write(").Append(access).Append(".X);\n");
            sb.Append(indent).Append("w.Write(").Append(access).Append(".Y);\n");
            sb.Append(indent).Append("w.Write(").Append(access).Append(".Z);\n");
            return true;
        }
        if (t == "AbilityKit.Core.Mathematics.Quat")
        {
            sb.Append(indent).Append("w.Write(").Append(access).Append(".X);\n");
            sb.Append(indent).Append("w.Write(").Append(access).Append(".Y);\n");
            sb.Append(indent).Append("w.Write(").Append(access).Append(".Z);\n");
            sb.Append(indent).Append("w.Write(").Append(access).Append(".W);\n");
            return true;
        }
        if (t == "AbilityKit.Core.Mathematics.Transform3")
        {
            sb.Append(indent).Append("w.Write(").Append(access).Append(".Position.X);\n");
            sb.Append(indent).Append("w.Write(").Append(access).Append(".Position.Y);\n");
            sb.Append(indent).Append("w.Write(").Append(access).Append(".Position.Z);\n");
            sb.Append(indent).Append("w.Write(").Append(access).Append(".Rotation.X);\n");
            sb.Append(indent).Append("w.Write(").Append(access).Append(".Rotation.Y);\n");
            sb.Append(indent).Append("w.Write(").Append(access).Append(".Rotation.Z);\n");
            sb.Append(indent).Append("w.Write(").Append(access).Append(".Rotation.W);\n");
            sb.Append(indent).Append("w.Write(").Append(access).Append(".Scale.X);\n");
            sb.Append(indent).Append("w.Write(").Append(access).Append(".Scale.Y);\n");
            sb.Append(indent).Append("w.Write(").Append(access).Append(".Scale.Z);\n");
            return true;
        }
        if (t == "AbilityKit.Deterministic.Fixed64")
        {
            sb.Append(indent).Append("w.Write(").Append(access).Append(".RawValue);\n");
            return true;
        }
        if (t == "AbilityKit.Attributes.Core.AttributeId")
        {
            sb.Append(indent).Append("w.Write(").Append(access).Append(".RawId);\n");
            return true;
        }
        return false;
    }

    private static string? ReadKnownLeaf(string t)
    {
        return t switch
        {
            "AbilityKit.Core.Mathematics.Vec3" =>
                "new AbilityKit.Core.Mathematics.Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle())",
            "AbilityKit.Core.Mathematics.Quat" =>
                "new AbilityKit.Core.Mathematics.Quat(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle())",
            "AbilityKit.Core.Mathematics.Transform3" =>
                "new AbilityKit.Core.Mathematics.Transform3(new AbilityKit.Core.Mathematics.Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()), new AbilityKit.Core.Mathematics.Quat(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()), new AbilityKit.Core.Mathematics.Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()))",
            "AbilityKit.Deterministic.Fixed64" =>
                "AbilityKit.Deterministic.Fixed64.FromRaw(r.ReadInt64())",
            "AbilityKit.Attributes.Core.AttributeId" =>
                "AbilityKit.Attributes.Core.AttributeId.FromRaw(r.ReadInt32())",
            _ => null,
        };
    }

    public static string ComponentSerialization(string ctx, List<PinnedComponent> entries,
        Dictionary<string, PlainTypeInfo> plainTypes, string header)
    {
        var serializable = entries.Where(e => e.Serialize && e.Definition is not null).ToList();

        var sb = new StringBuilder();
        sb.Append(header);
        sb.Append("\npublic static class ").Append(ctx).Append("ComponentSerialization {\n\n");

        AppendWrite(ctx, serializable, plainTypes, sb);
        sb.Append('\n');
        AppendRestore(ctx, serializable, plainTypes, sb);

        if (plainTypes.Values.Any(type => type.IsEnum))
        {
            sb.Append("\n    private static class EnumValues<T> where T : struct, System.Enum {\n");
            sb.Append("        internal static readonly System.Collections.Generic.HashSet<T> Defined = new System.Collections.Generic.HashSet<T>((T[])System.Enum.GetValues(typeof(T)));\n    }\n");
        }

        sb.Append("\n    private static bool ReadPresence(System.IO.BinaryReader r) {\n");
        sb.Append("        var value = r.ReadByte();\n        if (value > 1) throw new System.IO.InvalidDataException(\"Invalid presence marker.\");\n        return value == 1;\n    }\n");
        sb.Append("\n    private static int ReadCollectionCount(System.IO.BinaryReader r) {\n");
        sb.Append("        var count = r.ReadInt32();\n        if (count < -1 || count > r.BaseStream.Length - r.BaseStream.Position) throw new System.IO.InvalidDataException(\"Invalid collection count.\");\n        return count;\n    }\n");

        sb.Append("}\n");
        return sb.ToString();
    }

    private static void AppendWrite(string ctx, List<PinnedComponent> entries,
        Dictionary<string, PlainTypeInfo> plainTypes, StringBuilder sb)
    {
        sb.Append("    public static void Write(global::").Append(ctx).Append("Entity e, System.IO.BinaryWriter w) {\n");
        foreach (var entry in entries)
        {
            var def = entry.Definition!;
            var prop = Templates.LowerFirst(def.ComponentName);
            if (def.IsFlag)
            {
                sb.Append("        w.Write(e.is").Append(def.ComponentName).Append(");\n");
                continue;
            }

            sb.Append("        w.Write(e.has").Append(def.ComponentName).Append(");\n");
            sb.Append("        if (e.has").Append(def.ComponentName).Append(") {\n");
            sb.Append("            var p = e.").Append(prop).Append(";\n");
            AppendFieldWrites("p", def.Fields, plainTypes, sb, indent: "            ");
            sb.Append("        }\n");
        }
        sb.Append("    }\n");
    }

    private static void AppendFieldWrites(string access, List<FieldInfo> fields,
        Dictionary<string, PlainTypeInfo> plainTypes, StringBuilder sb, string indent)
    {
        foreach (var f in fields)
        {
            AppendSingleWrite(access, f, plainTypes, sb, indent);
        }
    }

    private static void AppendSingleWrite(string access, FieldInfo f,
        Dictionary<string, PlainTypeInfo> plainTypes, StringBuilder sb, string indent)
    {
        AppendValueWrite($"{access}.{Templates.Identifier(f.Name)}", f.TypeFqn, plainTypes, sb, indent, f.Name);
    }

    /// <summary>
    /// 只解析已解析的标准 Dictionary 形状；其它泛型仍由模型层拒绝。
    /// </summary>
    public static bool TryDictionary(string type, out string key, out string value)
    {
        const string prefix = "System.Collections.Generic.Dictionary<";
        key = value = "";
        if (!type.StartsWith(prefix, StringComparison.Ordinal) || !type.EndsWith('>')) return false;
        var arguments = type[prefix.Length..^1];
        var depth = 0;
        for (var i = 0; i < arguments.Length; i++)
        {
            if (arguments[i] == '<') depth++;
            if (arguments[i] == '>') depth--;
            if (arguments[i] != ',' || depth != 0) continue;
            key = arguments[..i].Trim();
            value = arguments[(i + 1)..].Trim();
            return true;
        }
        return false;
    }

    private static void AppendValueWrite(string expr, string t,
        Dictionary<string, PlainTypeInfo> plainTypes, StringBuilder sb, string indent, string path)
    {
        if (t == "string")
        {
            sb.AppendLine($"{indent}w.Write({expr} != null);");
            sb.AppendLine($"{indent}if ({expr} != null) w.Write({expr});");
            return;
        }

        if (PrimitiveReaders.ContainsKey(t))
        {
            sb.Append(indent).Append("w.Write(").Append(expr).Append(");\n");
            return;
        }

        if (WriteKnownLeaf(expr, t, sb, indent)) return;

        if (t.EndsWith("[]", StringComparison.Ordinal))
        {
            var elem = t[..^2];
            sb.Append(indent).Append("w.Write(").Append(expr).Append(" == null ? -1 : ").Append(expr).Append(".Length);\n");
            sb.Append(indent).Append("if (").Append(expr).Append(" != null) {\n");
            var index = "index" + path;
            sb.AppendLine($"{indent}    for (var {index} = 0; {index} < {expr}.Length; {index}++) {{");
            AppendValueWrite($"{expr}[{index}]", elem, plainTypes, sb, indent + "        ", path + "Item");
            sb.Append(indent).Append("    }\n");
            sb.Append(indent).Append("}\n");
            return;
        }

        if (TryDictionary(t, out var key, out var value))
        {
            sb.AppendLine($"{indent}w.Write({expr} == null ? -1 : {expr}.Count);");
            sb.AppendLine($"{indent}if ({expr} != null) {{");
            sb.AppendLine($"{indent}    if ({expr}.GetType() != typeof({t}) || !object.ReferenceEquals({expr}.Comparer, System.Collections.Generic.EqualityComparer<{key}>.Default)) throw new System.IO.InvalidDataException(\"Unsupported dictionary runtime shape or comparer.\");");
            sb.AppendLine($"{indent}    var keys{path} = System.Buffers.ArrayPool<int>.Shared.Rent({expr}.Count);");
            sb.AppendLine($"{indent}    try {{");
            sb.AppendLine($"{indent}        var count{path} = 0;");
            sb.AppendLine($"{indent}        foreach (var pair{path} in {expr}) keys{path}[count{path}++] = (int)pair{path}.Key;");
            sb.AppendLine($"{indent}        System.Array.Sort(keys{path}, 0, count{path});");
            sb.AppendLine($"{indent}        for (var index{path} = 0; index{path} < count{path}; index{path}++) {{");
            sb.AppendLine($"{indent}            var key{path} = ({key})keys{path}[index{path}];");
            AppendValueWrite("key" + path, key, plainTypes, sb, indent + "            ", path + "Key");
            sb.AppendLine($"{indent}            var item{path} = {expr}[key{path}];");
            AppendValueWrite("item" + path, value, plainTypes, sb, indent + "            ", path + "Value");
            sb.AppendLine($"{indent}        }}\n{indent}    }} finally {{");
            sb.AppendLine($"{indent}        System.Buffers.ArrayPool<int>.Shared.Return(keys{path});");
            sb.AppendLine($"{indent}    }}\n{indent}}}");
            return;
        }

        if (plainTypes.TryGetValue(t, out var info) && !info.IsEnum)
        {
            if (info.Kind == "class")
            {
                sb.AppendLine($"{indent}w.Write({expr} != null);");
                sb.AppendLine($"{indent}if ({expr} != null) {{");
                indent += "    ";
            }
            foreach (var field in info.Fields)
                AppendValueWrite(expr + "." + Templates.Identifier(field.Name), field.TypeFqn, plainTypes, sb, indent, path + field.Name);
            if (info.Kind == "class") sb.AppendLine(indent[..^4] + "}");
            return;
        }

        sb.AppendLine($"{indent}if (!EnumValues<{t}>.Defined.Contains({expr})) throw new System.IO.InvalidDataException(\"Unknown enum value.\");");
        sb.Append(indent).Append("w.Write((int)(").Append(expr).Append("));\n");
    }

    private static int DictionaryDepth(string type, Dictionary<string, PlainTypeInfo> plainTypes)
    {
        if (type.EndsWith("[]", StringComparison.Ordinal)) return DictionaryDepth(type[..^2], plainTypes);
        if (TryDictionary(type, out _, out var value)) return 1 + DictionaryDepth(value, plainTypes);
        if (KnownLeafTypes.Contains(type) || !plainTypes.TryGetValue(type, out var data) || data.IsEnum) return 0;
        return data.Fields.Max(field => DictionaryDepth(field.TypeFqn, plainTypes));
    }

    private static void AppendRestore(string ctx, List<PinnedComponent> entries,
        Dictionary<string, PlainTypeInfo> plainTypes, StringBuilder sb)
    {
        var inspectable = entries.Select(entry => entry.Definition!)
            .Where(def => def.IsBlob && !def.IsFlag && def.Fields.Max(field => DictionaryDepth(field.TypeFqn, plainTypes)) == 1)
            .ToHashSet();
        sb.Append("    public static void Restore(global::").Append(ctx).Append("Entity e, System.IO.BinaryReader r) {\n");
        if (inspectable.Count != 0)
        {
            sb.Append("        RestoreForInspection(e, r, null, null);\n    }\n\n");
            sb.Append("    /// <summary>\n    /// 仅对指定的单层字典组件校验而不挂载；其余组件正常恢复。键集合由调用方独占并使用默认比较器。\n    /// </summary>\n");
            sb.Append("    internal static void RestoreForInspection(global::").Append(ctx).Append("Entity e, System.IO.BinaryReader r, System.Type validateOnly, System.Collections.Generic.HashSet<int> inspectionKeys) {\n");
        }
        foreach (var entry in entries)
        {
            var def = entry.Definition!;
            if (def.IsFlag)
            {
                sb.Append("        if (r.ReadBoolean()) {\n");
                sb.Append("            e.is").Append(def.ComponentName).Append(" = true;\n");
                sb.Append("        } else {\n");
                sb.Append("            e.is").Append(def.ComponentName).Append(" = false;\n");
                sb.Append("        }\n");
                continue;
            }

            var locals = new List<string>();
            var used = new HashSet<string>(StringComparer.Ordinal) { "e", "r" };
            if (inspectable.Count != 0) used.UnionWith(new[] { "validateOnly", "inspectionKeys" });
            if (inspectable.Contains(def))
            {
                var inspectionLocals = new HashSet<string>(used, StringComparer.Ordinal);
                sb.Append("        if (validateOnly == typeof(global::").Append(def.ClassFqn).Append(")) {\n");
                sb.Append("            if (r.ReadBoolean()) {\n");
                foreach (var field in def.Fields)
                {
                    var local = AllocateLocal(Templates.LowerFirst(field.Name), inspectionLocals);
                    AppendValueRestore(local, field.TypeFqn, plainTypes, sb, "                ", inspectionLocals, validateOnly: true);
                }
                sb.Append("            }\n        } else ");
            }
            else sb.Append("        ");
            sb.Append("if (r.ReadBoolean()) {\n");
            foreach (var f in def.Fields)
            {
                var local = AllocateLocal(Templates.LowerFirst(f.Name), used);
                AppendValueRestore(local, f.TypeFqn, plainTypes, sb, "            ", used);
                locals.Add(local);
            }
            sb.Append("            e.Replace").Append(def.ComponentName)
              .Append('(').Append(string.Join(", ", locals)).Append(");\n");
            sb.Append("        } else if (e.has").Append(def.ComponentName).Append(") {\n");
            sb.Append("            e.Remove").Append(def.ComponentName).Append("();\n");
            sb.Append("        }\n");
        }
        sb.Append("    }\n");
    }

    private static string AllocateLocal(string preferred, HashSet<string> used)
    {
        var stem = preferred.TrimStart('@');
        var candidate = stem;
        for (var suffix = 2; !used.Add(candidate); suffix++) candidate = stem + "_" + suffix;
        return Templates.Identifier(candidate);
    }

    private static void AppendValueRestore(string local, string t,
        Dictionary<string, PlainTypeInfo> plainTypes, StringBuilder sb, string indent, HashSet<string> used,
        bool validateOnly = false)
    {
        var assignment = validateOnly ? "" : $"var {local} = ";
        if (t == "string")
        {
            sb.AppendLine(validateOnly ? $"{indent}if (ReadPresence(r)) r.ReadString();" : $"{indent}var {local} = ReadPresence(r) ? r.ReadString() : null;");
            return;
        }
        if (PrimitiveReaders.TryGetValue(t, out var reader))
        {
            sb.AppendLine($"{indent}{assignment}r.{reader}();");
            return;
        }
        var knownLeaf = ReadKnownLeaf(t);
        if (knownLeaf is not null)
        {
            sb.AppendLine($"{indent}{assignment}{knownLeaf};");
            return;
        }
        if (t.EndsWith("[]", StringComparison.Ordinal))
        {
            var elem = t[..^2];
            var count = AllocateLocal(local + "Count", used);
            var index = AllocateLocal(local + "Index", used);
            var item = AllocateLocal(local + "Item", used);
            sb.AppendLine($"{indent}var {count} = ReadCollectionCount(r);");
            if (!validateOnly) sb.AppendLine($"{indent}var {local} = {count} == -1 ? null : new {elem}[{count}];");
            sb.AppendLine($"{indent}for (var {index} = 0; {index} < {count}; {index}++) {{");
            AppendValueRestore(item, elem, plainTypes, sb, indent + "    ", used, validateOnly);
            if (!validateOnly) sb.Append($"{indent}    {local}[{index}] = {item};\n");
            sb.AppendLine(indent + "}");
            return;
        }
        if (TryDictionary(t, out var key, out var value))
        {
            var count = AllocateLocal(local + "Count", used);
            var index = AllocateLocal(local + "Index", used);
            var keyLocal = AllocateLocal(local + "Key", used);
            var valueLocal = AllocateLocal(local + "Value", used);
            sb.AppendLine($"{indent}var {count} = ReadCollectionCount(r);");
            if (key != "int")
                sb.AppendLine($"{indent}if ({count} > EnumValues<{key}>.Defined.Count) throw new System.IO.InvalidDataException(\"Too many distinct enum keys.\");");
            if (validateOnly) sb.AppendLine($"{indent}inspectionKeys.Clear();");
            else
            {
                var capacity = key == "int" ? "" : count;
                sb.AppendLine($"{indent}var {local} = {count} == -1 ? null : new {t}({capacity});");
            }
            sb.AppendLine($"{indent}for (var {index} = 0; {index} < {count}; {index}++) {{");
            AppendValueRestore(keyLocal, key, plainTypes, sb, indent + "    ", used);
            var duplicate = validateOnly ? $"!inspectionKeys.Add((int){keyLocal})" : $"{local}.ContainsKey({keyLocal})";
            sb.AppendLine($"{indent}    if ({duplicate}) throw new System.IO.InvalidDataException(\"Duplicate dictionary key.\");");
            AppendValueRestore(valueLocal, value, plainTypes, sb, indent + "    ", used, validateOnly);
            if (!validateOnly) sb.Append($"{indent}    {local}.Add({keyLocal}, {valueLocal});\n");
            sb.AppendLine(indent + "}");
            return;
        }
        if (plainTypes.TryGetValue(t, out var single) && !single.IsEnum)
        {
            var nullable = single.Kind == "class";
            if (!validateOnly) sb.AppendLine($"{indent}var {local} = {(nullable ? "ReadPresence(r) ? new " + t + "() : null" : "new " + t + "()")};");
            if (nullable) sb.AppendLine(validateOnly ? $"{indent}if (ReadPresence(r)) {{" : $"{indent}if ({local} != null) {{");
            var inner = nullable ? indent + "    " : indent;
            foreach (var field in single.Fields)
            {
                var nested = AllocateLocal(local + field.Name, used);
                AppendValueRestore(nested, field.TypeFqn, plainTypes, sb, inner, used, validateOnly);
                if (!validateOnly) sb.AppendLine($"{inner}{local}.{Templates.Identifier(field.Name)} = {nested};");
            }
            if (nullable) sb.AppendLine(indent + "}");
            return;
        }
        if (plainTypes.TryGetValue(t, out var info) && info.IsEnum)
        {
            sb.AppendLine($"{indent}var {local} = ({t})r.ReadInt32();");
            sb.AppendLine($"{indent}if (!EnumValues<{t}>.Defined.Contains({local})) throw new System.IO.InvalidDataException(\"Unknown enum value.\");");
            return;
        }
        throw new InvalidOperationException($"序列化恢复生成遇到未支持字段类型（校验阶段应已拦截）: {t}");
    }
}
