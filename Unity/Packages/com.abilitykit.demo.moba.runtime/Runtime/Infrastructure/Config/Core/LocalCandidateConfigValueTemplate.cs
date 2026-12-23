using System;
using System.Collections.Generic;
using System.Linq;
#if !ENABLE_IL2CPP
using System.Linq.Expressions;
#endif
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace AbilityKit.Demo.Moba.Config.Core
{
    /// <summary>
    /// StateSync 配置试点的封闭纯值图编解码器。元数据归当前资源版本，
    /// 冻结节点不持有调用方 DTO；材料化仅创建独立 DTO 和数组。
    /// </summary>
    internal sealed class LocalCandidateConfigValueCodec
    {
        internal const int MaxNodes = 65536;
        internal const int MaxDepth = 64;
        private readonly Dictionary<Type, Shape> _shapes = new();
        private readonly Func<long, bool> _reserveMetadata;

        private readonly bool _compileWriters;
        internal int CompiledWriterCount { get; private set; }

        internal LocalCandidateConfigValueCodec(Func<long, bool> reserveMetadata, bool compileWriters = false)
        {
            _reserveMetadata = reserveMetadata ?? throw new ArgumentNullException(nameof(reserveMetadata));
            _compileWriters = compileWriters;
        }

        /// <summary>
        /// 不支持形状和预算不足是显式结果；读取字段等原始异常不吞掉。
        /// </summary>
        internal FreezeResult Freeze(Array rows, Type dtoType, int remainingNodes, out Template template)
        {
            template = null;
            if (rows == null || rows.GetType() != dtoType.MakeArrayType()) return FreezeResult.Unsupported;
            try
            {
                template = Template.Capture(rows, dtoType, this, remainingNodes);
                return FreezeResult.Success;
            }
            catch (ShapeException) { return FreezeResult.Unsupported; }
            catch (LimitException) { return FreezeResult.Limit; }
        }

        /// <summary>
        /// 固定格式及字段形状参与本地模板身份；形状不匹配的类型不准入。
        /// </summary>
        internal static string ShapeIdentity(Type type)
        {
            var text = new StringBuilder(type.FullName).Append('|').Append(type.BaseType?.FullName)
                .Append('|').Append(type.IsAbstract ? '1' : '0');
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .OrderBy(field => field.DeclaringType.FullName, StringComparer.Ordinal)
                .ThenBy(field => field.Name, StringComparer.Ordinal))
                text.Append('|').Append(field.DeclaringType.FullName).Append(':').Append(field.Name)
                    .Append(':').Append(field.FieldType.FullName).Append(':').Append(field.IsPublic ? '1' : '0')
                    .Append(field.IsInitOnly ? '1' : '0');
            foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .OrderBy(property => property.Name, StringComparer.Ordinal))
                text.Append("|property:").Append(property.Name).Append(':').Append(property.PropertyType.FullName);
            using var hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(text.ToString()))).Replace("-", string.Empty);
        }

        private Shape GetShape(Type type)
        {
            if (_shapes.TryGetValue(type, out var cached)) return cached;
            if (type.IsArray)
            {
                if (type.GetArrayRank() != 1 || type != type.GetElementType().MakeArrayType() ||
                    !ApprovedElement(type.GetElementType())) throw new ShapeException();
            }
            else if (!IsScalar(type))
            {
                if (!LocalCandidateConfigValueSchema.Pins.TryGetValue(type, out var identity) ||
                    identity != ShapeIdentity(type) || !type.IsClass || type.IsAbstract ||
                    type.GetConstructor(Type.EmptyTypes) == null ||
                    type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Length != 0 ||
                    type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Length != 0 ||
                    type.GetCustomAttributes(true).Any(IsJsonCustomization)) throw new ShapeException();
                for (var parent = type.BaseType; parent != null && parent != typeof(object); parent = parent.BaseType)
                    if (!LocalCandidateConfigValueSchema.Pins.TryGetValue(parent, out var parentIdentity) ||
                        parentIdentity != ShapeIdentity(parent) ||
                        parent.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Length != 0 ||
                        parent.GetProperties(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly).Length != 0)
                        throw new ShapeException();
            }
            var fields = !type.IsArray && !IsScalar(type)
                ? type.GetFields(BindingFlags.Instance | BindingFlags.Public)
                    .OrderBy(field => field.DeclaringType.FullName, StringComparer.Ordinal)
                    .ThenBy(field => field.Name, StringComparer.Ordinal).ToArray()
                : Array.Empty<FieldInfo>();
            if (fields.Any(field => field.IsInitOnly || field.IsLiteral ||
                field.GetCustomAttributes(true).Any(IsJsonCustomization))) throw new ShapeException();
            long payload = 144L + type.FullName.Length * 2L;
            foreach (var field in fields) payload = checked(payload + 80L + field.Name.Length * 2L);
            var compile = _compileWriters && CanCompile(fields);
            if (compile) payload = checked(payload + 256L + fields.Length * 128L);
            if (!_reserveMetadata(payload)) throw new LimitException();
            var shape = new Shape(type, fields, compile);
            _shapes.Add(type, shape);
            if (shape.Write != null) CompiledWriterCount++;
            return shape;
        }

        private static bool IsJsonCustomization(object attribute) =>
            attribute.GetType().Namespace?.StartsWith("Newtonsoft.Json", StringComparison.Ordinal) == true;

        private static bool ApprovedElement(Type type) => IsScalar(type) ||
            type.IsArray && type.GetArrayRank() == 1 && ApprovedElement(type.GetElementType()) ||
            LocalCandidateConfigValueSchema.Pins.TryGetValue(type, out var identity) && identity == ShapeIdentity(type);

        private static bool IsScalar(Type type) => type == typeof(string) || type.IsEnum ||
            type == typeof(bool) || type == typeof(byte) || type == typeof(sbyte) ||
            type == typeof(short) || type == typeof(ushort) || type == typeof(int) || type == typeof(uint) ||
            type == typeof(long) || type == typeof(ulong) || type == typeof(float) || type == typeof(double) ||
            type == typeof(decimal) || type == typeof(char);

        internal enum FreezeResult { Success, Unsupported, Limit }

        /// <summary>
        /// 仅表示私有模板完整性失败，可由加载适配器逐出并单次回原解码。
        /// </summary>
        internal sealed class IntegrityException : Exception { }
        private sealed class ShapeException : Exception { }
        private sealed class LimitException : Exception { }

        private static bool CanCompile(FieldInfo[] fields)
        {
#if ENABLE_IL2CPP
            return false;
#elif UNITY_EDITOR || ENABLE_MONO
            return fields.Length > 0;
#elif NET5_0_OR_GREATER
            return fields.Length > 0 && RuntimeFeature.IsDynamicCodeCompiled;
#else
            return false;
#endif
        }

        private delegate void WriteFields(object target, int[] children, int depth, Func<int, Type, int, object> read);

        private sealed class Shape
        {
            internal readonly Type Type;
            internal readonly FieldInfo[] Fields;
            internal readonly bool Scalar;
            internal readonly Type ElementType;
            internal readonly WriteFields Write;

            internal Shape(Type type, FieldInfo[] fields, bool compile)
            {
                Type = type;
                Fields = fields;
                Scalar = IsScalar(type);
                ElementType = type.IsArray ? type.GetElementType() : null;
#if !ENABLE_IL2CPP
                if (compile) Write = CompileWriter(type, fields);
#endif
            }

#if !ENABLE_IL2CPP
            private static WriteFields CompileWriter(Type type, FieldInfo[] fields)
            {
                var target = Expression.Parameter(typeof(object));
                var children = Expression.Parameter(typeof(int[]));
                var depth = Expression.Parameter(typeof(int));
                var read = Expression.Parameter(typeof(Func<int, Type, int, object>));
                var instance = Expression.Convert(target, type);
                var writes = fields.Select((field, index) => Expression.Assign(Expression.Field(instance, field),
                    Expression.Convert(Expression.Invoke(read, Expression.ArrayIndex(children, Expression.Constant(index)),
                        Expression.Constant(field.FieldType, typeof(Type)), depth), field.FieldType)));
                try
                {
                    return Expression.Lambda<WriteFields>(Expression.Block(writes), target, children, depth, read).Compile();
                }
                catch (NotSupportedException) { return null; }
            }
#endif
        }

        private sealed class Node
        {
            internal readonly Shape Shape;
            internal readonly object Scalar;
            internal readonly int[] Children;
            internal readonly int Height;
            internal Node(Shape shape, object scalar, int[] children, int height)
            { Shape = shape; Scalar = scalar; Children = children; Height = height; }
        }

        private sealed class IdentityComparer : IEqualityComparer<object>
        {
            internal static readonly IdentityComparer Instance = new();
            public new bool Equals(object left, object right) => ReferenceEquals(left, right);
            public int GetHashCode(object value) => RuntimeHelpers.GetHashCode(value);
        }

        private sealed class Builder
        {
            private readonly LocalCandidateConfigValueCodec _codec;
            private readonly int _remainingNodes;
            private readonly Dictionary<object, int> _references = new(IdentityComparer.Instance);
            internal readonly List<Node> Nodes = new();
            internal long PayloadBytes { get; private set; }

            internal Builder(LocalCandidateConfigValueCodec codec, int remainingNodes)
            { _codec = codec; _remainingNodes = Math.Min(remainingNodes, MaxNodes); }

            internal int Visit(object value, int depth)
            {
                if (depth > MaxDepth) throw new LimitException();
                if (value == null) return -1;
                var type = value.GetType();
                var scalar = IsScalar(type);
                if (!scalar && _references.TryGetValue(value, out var previous))
                {
                    if (Nodes[previous] == null) throw new ShapeException();
                    if (depth + Nodes[previous].Height > MaxDepth) throw new LimitException();
                    return previous;
                }
                if (Nodes.Count >= _remainingNodes) throw new LimitException();
                var shape = _codec.GetShape(type);
                var index = Nodes.Count;
                Nodes.Add(null);
                if (!scalar) _references.Add(value, index);
                var array = value as Array;
                var count = scalar ? 0 : array?.Length ?? shape.Fields.Length;
                if (count > _remainingNodes - Nodes.Count) throw new LimitException();
                var children = count == 0 ? Array.Empty<int>() : new int[count];
                var height = 0;
                for (var child = 0; child < count; child++)
                {
                    children[child] = Visit(array != null ? array.GetValue(child) : shape.Fields[child].GetValue(value), depth + 1);
                    height = Math.Max(height, children[child] < 0 ? 1 : Nodes[children[child]].Height + 1);
                }
                Nodes[index] = new Node(shape, scalar ? value : null, children, height);
                PayloadBytes = checked(PayloadBytes + 80L + count * 16L + (value is string text ? text.Length * 2L : 0));
                return index;
            }
        }

        /// <summary>
        /// 私有封存节点仅由材料化器读取。别名只在当前交付内部保持，
        /// DTO、数组以及调用方后续写入均不能反向修改模板或另一世界。
        /// </summary>
        internal sealed class Template
        {
            private const int Format = 1;
            private readonly int _format = Format;
            private readonly Type _dtoType;
            private readonly Node[] _nodes;
            private readonly int _root;
            internal long PayloadBytes { get; }
            internal int NodeCount { get; }

            private Template(Type dtoType, Node[] nodes, int root, long payloadBytes)
            { _dtoType = dtoType; _nodes = nodes; _root = root; PayloadBytes = payloadBytes; NodeCount = nodes.Length; }

            internal static Template Capture(Array rows, Type dtoType, LocalCandidateConfigValueCodec codec, int remainingNodes)
            {
                var builder = new Builder(codec, remainingNodes);
                var root = builder.Visit(rows, 0);
                return new Template(dtoType, builder.Nodes.ToArray(), root, builder.PayloadBytes);
            }

            internal Array Materialize(Type dtoType) => Materialize(dtoType, null, null);

            internal Array Materialize(Type dtoType, object[] copies, bool[] visiting)
            {
                if (_format != Format || dtoType != _dtoType || _nodes == null || _nodes.Length > MaxNodes ||
                    _root < 0 || _root >= _nodes.Length || _nodes[_root]?.Shape?.Type != dtoType.MakeArrayType())
                    throw new IntegrityException();
                copies ??= new object[_nodes.Length];
                visiting ??= new bool[_nodes.Length];
                if (copies.Length < _nodes.Length || visiting.Length < _nodes.Length) throw new IntegrityException();
                Func<int, Type, int, object> readField = null;
                try { return (Array)Read(_root, dtoType.MakeArrayType(), 0); }
                finally
                {
                    Array.Clear(copies, 0, _nodes.Length);
                    Array.Clear(visiting, 0, _nodes.Length);
                }

                object Read(int index, Type expected, int depth)
                {
                    if (depth > MaxDepth || index < -1 || index >= _nodes.Length) throw new IntegrityException();
                    if (index == -1)
                    {
                        if (expected.IsValueType) throw new IntegrityException();
                        return null;
                    }
                    var node = _nodes[index];
                    if (node?.Shape == null || node.Children == null || node.Height < 0 ||
                        (expected != node.Shape.Type && !expected.IsAssignableFrom(node.Shape.Type)) ||
                        depth + node.Height > MaxDepth || visiting[index]) throw new IntegrityException();
                    if (copies[index] != null) return copies[index];
                    var type = node.Shape.Type;
                    if (node.Shape.Scalar)
                    {
                        if (node.Scalar == null || node.Scalar.GetType() != type || node.Children.Length != 0)
                            throw new IntegrityException();
                        return node.Scalar;
                    }
                    visiting[index] = true;
                    var element = node.Shape.ElementType;
                    if (element == null && node.Children.Length != node.Shape.Fields.Length) throw new IntegrityException();
                    var copy = element == null ? Activator.CreateInstance(type) : Array.CreateInstance(element, node.Children.Length);
                    copies[index] = copy;
                    if (node.Shape.Write != null)
                    {
                        readField ??= Read;
                        node.Shape.Write(copy, node.Children, depth + 1, readField);
                    }
                    else if (element == null)
                    {
                        for (var child = 0; child < node.Children.Length; child++)
                        {
                            var field = node.Shape.Fields[child];
                            field.SetValue(copy, Read(node.Children[child], field.FieldType, depth + 1));
                        }
                    }
                    else if (copy is object[] references)
                    {
                        for (var child = 0; child < references.Length; child++)
                            references[child] = Read(node.Children[child], element, depth + 1);
                    }
                    else if (element == typeof(int))
                    {
                        var integers = (int[])copy;
                        for (var child = 0; child < integers.Length; child++)
                            integers[child] = (int)Read(node.Children[child], element, depth + 1);
                    }
                    else
                    {
                        var array = (Array)copy;
                        for (var child = 0; child < array.Length; child++)
                            array.SetValue(Read(node.Children[child], element, depth + 1), child);
                    }
                    visiting[index] = false;
                    return copy;
                }
            }
        }
    }
}
