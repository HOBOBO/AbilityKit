using AbilityKit.Triggering.Registry;

namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 存放运行时标识的可读名称，供诊断反向查找而非决定绑定。
    /// </summary>
    public interface IIdNameRegistry
    {
        /// <summary>
        /// 登记函数 ID 的可读名称，不注册函数委托。
        /// </summary>
        void RegisterFunction(FunctionId id, string name);
        /// <summary>
        /// 登记动作 ID 的可读名称，不注册动作委托。
        /// </summary>
        void RegisterAction(ActionId id, string name);

        /// <summary>
        /// 登记黑板 ID 的可读名称，不创建黑板。
        /// </summary>
        void RegisterBoard(int boardId, string name);
        /// <summary>
        /// 登记黑板键 ID 的可读名称，不声明板内键。
        /// </summary>
        void RegisterKey(int keyId, string name);
        /// <summary>
        /// 登记字段 ID 的可读名称，不创建载荷访问器。
        /// </summary>
        void RegisterField(int fieldId, string name);

        /// <summary>
        /// 反查函数 ID 的名称；未登记时返回 false。
        /// </summary>
        bool TryGetFunctionName(FunctionId id, out string name);
        /// <summary>
        /// 反查动作 ID 的名称；未登记时返回 false。
        /// </summary>
        bool TryGetActionName(ActionId id, out string name);

        /// <summary>
        /// 反查黑板 ID 的名称；未登记时返回 false。
        /// </summary>
        bool TryGetBoardName(int boardId, out string name);
        /// <summary>
        /// 反查黑板键 ID 的名称；未登记时返回 false。
        /// </summary>
        bool TryGetKeyName(int keyId, out string name);
        /// <summary>
        /// 反查载荷字段 ID 的名称；未登记时返回 false。
        /// </summary>
        bool TryGetFieldName(int fieldId, out string name);
    }
}
