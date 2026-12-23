using Microsoft.CodeAnalysis;

namespace AbilityKit.Demo.Moba.CodeGen
{
    internal static class GeneratedCodeSymbolRules
    {
        /// <summary>
        /// 清单声明必须是具体非泛型类型；仅引用类型的清单不要求具备无参构造函数。
        /// </summary>
        public static bool IsConcreteNonGeneric(INamedTypeSymbol type)
        {
            return !type.IsAbstract && !type.IsGenericType;
        }

        /// <summary>
        /// 判断同程序集生成代码能否调用无参构造函数，不适用于要求公开构造函数的注册链。
        /// </summary>
        public static bool HasAssemblyAccessibleParameterlessConstructor(INamedTypeSymbol type)
        {
            foreach (var constructor in type.InstanceConstructors)
            {
                if (constructor.Parameters.Length == 0 && IsAssemblyAccessible(constructor.DeclaredAccessibility))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// 满足公开无参构造约束。程序集内可调用的非公开构造函数和带可选参数的构造函数均不适用。
        /// </summary>
        public static bool HasPublicParameterlessConstructor(INamedTypeSymbol type)
        {
            foreach (var constructor in type.InstanceConstructors)
            {
                if (constructor.Parameters.Length == 0 && constructor.DeclaredAccessibility == Accessibility.Public)
                    return true;
            }

            return false;
        }

        public static bool CanReferenceType(ITypeSymbol? type)
        {
            if (type == null || type.TypeKind == TypeKind.Error || type.TypeKind == TypeKind.TypeParameter)
            {
                return false;
            }

            if (type is IArrayTypeSymbol arrayType)
            {
                return CanReferenceType(arrayType.ElementType);
            }

            if (type is IPointerTypeSymbol pointerType)
            {
                return CanReferenceType(pointerType.PointedAtType);
            }

            if (!(type is INamedTypeSymbol namedType) || namedType.IsUnboundGenericType)
            {
                return false;
            }

            for (var current = namedType; current != null; current = current.ContainingType)
            {
                if (!IsAssemblyAccessible(current.DeclaredAccessibility))
                {
                    return false;
                }
            }

            foreach (var typeArgument in namedType.TypeArguments)
            {
                if (!CanReferenceType(typeArgument))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsAssemblyAccessible(Accessibility accessibility)
        {
            return accessibility == Accessibility.Public ||
                   accessibility == Accessibility.Internal ||
                   accessibility == Accessibility.ProtectedOrInternal;
        }
    }
}
