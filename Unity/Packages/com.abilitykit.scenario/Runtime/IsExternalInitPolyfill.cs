#if !NET5_0_OR_GREATER
namespace System.Runtime.CompilerServices
{
    /// <summary>
    /// 为未提供 IsExternalInit 的目标补齐 init 访问器所需的编译类型；仅本程序集可见。
    /// </summary>
    internal static class IsExternalInit { }
}
#endif
