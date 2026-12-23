#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Reflection;

namespace AbilityKit.Demo.Moba
{
    /// <summary>
    /// 开发回退只构造本程序集生成代码能够直接调用无参构造函数的类型。
    /// 发现范围、注册顺序和完整性由各清单的消费者负责。
    /// </summary>
    internal static class MobaManifestActivation
    {
        internal static TContract Create<TContract>(Type type, string kind) where TContract : class
        {
            if (!type.IsClass || type.IsAbstract || type.IsGenericType || !typeof(TContract).IsAssignableFrom(type))
                throw new InvalidOperationException(
                    $"MOBA {kind} '{type.FullName}' must be a concrete non-generic {typeof(TContract).Name}.");

            for (var current = type; current != null && current.IsNested; current = current.DeclaringType)
            {
                if (!current.IsNestedPublic && !current.IsNestedAssembly && !current.IsNestedFamORAssem)
                    throw new InvalidOperationException($"MOBA {kind} '{type.FullName}' is inaccessible to generated code.");
            }

            var constructor = type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, Type.EmptyTypes, null);
            if (constructor == null || !(constructor.IsPublic || constructor.IsAssembly || constructor.IsFamilyOrAssembly))
                throw new InvalidOperationException(
                    $"MOBA {kind} '{type.FullName}' needs a parameterless constructor accessible to generated code.");

            try
            {
                return (TContract)constructor.Invoke(null);
            }
            catch (TargetInvocationException ex)
            {
                throw new InvalidOperationException($"Failed to construct reflected MOBA {kind}: {type.FullName}", ex.InnerException ?? ex);
            }
        }
    }
}
#endif
