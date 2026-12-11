using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Registry;

namespace AbilityKit.Triggering.Runtime
{
    /// <summary>
    /// 以独立映射保存不同类别的 ID 与可读名称。
    /// </summary>
    public sealed class IdNameRegistry : IIdNameRegistry
    {
        private readonly Dictionary<int, string> _functions = new Dictionary<int, string>();
        private readonly Dictionary<int, string> _actions = new Dictionary<int, string>();
        private readonly Dictionary<int, string> _boards = new Dictionary<int, string>();
        private readonly Dictionary<int, string> _keys = new Dictionary<int, string>();
        private readonly Dictionary<int, string> _fields = new Dictionary<int, string>();

        /// <summary>
        /// 登记函数 ID 的可读名称，不注册函数委托。
        /// </summary>
        public void RegisterFunction(FunctionId id, string name) => Register(_functions, id.Value, name);
        /// <summary>
        /// 登记动作 ID 的可读名称，不注册动作委托。
        /// </summary>
        public void RegisterAction(ActionId id, string name) => Register(_actions, id.Value, name);

        /// <summary>
        /// 登记黑板 ID 的可读名称，不创建黑板。
        /// </summary>
        public void RegisterBoard(int boardId, string name) => Register(_boards, boardId, name);
        /// <summary>
        /// 登记黑板键 ID 的可读名称，不声明板内键。
        /// </summary>
        public void RegisterKey(int keyId, string name) => Register(_keys, keyId, name);
        /// <summary>
        /// 登记字段 ID 的可读名称，不创建载荷访问器。
        /// </summary>
        public void RegisterField(int fieldId, string name) => Register(_fields, fieldId, name);

        /// <summary>
        /// 反查函数 ID 的名称；未登记时返回 false。
        /// </summary>
        public bool TryGetFunctionName(FunctionId id, out string name) => _functions.TryGetValue(id.Value, out name);
        /// <summary>
        /// 反查动作 ID 的名称；未登记时返回 false。
        /// </summary>
        public bool TryGetActionName(ActionId id, out string name) => _actions.TryGetValue(id.Value, out name);

        /// <summary>
        /// 反查黑板 ID 的名称；未登记时返回 false。
        /// </summary>
        public bool TryGetBoardName(int boardId, out string name) => _boards.TryGetValue(boardId, out name);
        /// <summary>
        /// 反查黑板键 ID 的名称；未登记时返回 false。
        /// </summary>
        public bool TryGetKeyName(int keyId, out string name) => _keys.TryGetValue(keyId, out name);
        /// <summary>
        /// 反查载荷字段 ID 的名称；未登记时返回 false。
        /// </summary>
        public bool TryGetFieldName(int fieldId, out string name) => _fields.TryGetValue(fieldId, out name);

        private static void Register(Dictionary<int, string> map, int id, string name)
        {
            if (id == 0) throw new ArgumentOutOfRangeException(nameof(id), "id must not be 0");
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("name is null or empty", nameof(name));
            map[id] = name;
        }
    }
}
