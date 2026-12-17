using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace AbilityKit.Modifiers.Examples
{
    /*
     * 标签修改器示例
     */

    /// <summary>
    /// 标签修改器目标接口。
    /// 实现此接口的对象可以接收标签修改。
    /// </summary>
    public interface ITagModifierTarget
    {
        /// <summary>
        /// 添加标签
        /// </summary>
        void AddTag(string tag, int sourceId);

        /// <summary>
        /// 移除标签
        /// </summary>
        void RemoveTag(string tag, int sourceId);

        /// <summary>
        /// 是否拥有标签
        /// </summary>
        bool HasTag(string tag);

        /// <summary>
        /// 获取所有标签（用于调试）
        /// </summary>
        IReadOnlyCollection<string> GetTags();

        /// <summary>
        /// 获取标签来源映射（用于调试）
        /// </summary>
        IReadOnlyDictionary<string, int> GetTagSources();
    }

    /// <summary>
    /// 标签修改器处理器。
    /// 处理标签的添加和移除。
    ///
    /// 用法：
    /// ```csharp
    /// var target = new CharacterTags();
    /// var handler = new TagModifierHandler(target);
    ///
    /// // 添加标签
    /// var mod = ModifierData.Custom(
    ///     key: ModifierKey.Create(...),
    ///     op: ModifierOp.Custom,
    ///     customData: CustomModifierData.String("Invincible")
    /// );
    /// handler.Apply(default, mod, context);  // 添加 Invincible 标签
    ///
    /// // 移除标签
    /// var mod2 = ModifierData.Custom(
    ///     key: ModifierKey.Create(...),
    ///     op: ModifierOp.Custom + 1,  // 表示移除
    ///     customData: CustomModifierData.String("Invincible")
    /// );
    /// ```
    /// </summary>
    public struct TagModifierHandler : IModifierHandler<string>
    {
        private readonly ITagModifierTarget _target;

        /// <summary>
        /// 绑定用于附加和移除标签的示例目标。
        /// </summary>
        public TagModifierHandler(ITagModifierTarget target)
        {
            _target = target;
        }

        /// <summary>
        /// 应用标签修改。
        /// Op.Custom 表示添加标签，Op.Custom + 1 表示移除标签。
        /// </summary>
        public string Apply(string baseValue, in ModifierData modifier, IModifierContext context)
        {
            var tag = modifier.CustomData.StringValue;
            if (string.IsNullOrEmpty(tag)) return baseValue;

            if (modifier.Op == ModifierOp.Custom)
            {
                _target?.AddTag(tag, modifier.SourceId);
            }
            else if ((int)modifier.Op == (int)ModifierOp.Custom + 1)
            {
                _target?.RemoveTag(tag, modifier.SourceId);
            }

            return baseValue;
        }

        /// <summary>
        /// 按序号而非区域性规则比较标签文本。
        /// </summary>
        public int Compare(string a, string b) => string.Compare(a, b, StringComparison.Ordinal);

        /// <summary>
        /// 取第一个标签文本；没有候选时返回空字符串。
        /// </summary>
        public string Combine(in Span<string> values) => values.Length > 0 ? values[0] : string.Empty;
    }

    /*
     * 状态修改器示例
     */

    /// <summary>
    /// 状态修改器目标接口。
    /// 实现此接口的对象可以接收状态修改（保存/恢复）。
    /// </summary>
    public interface IStateModifierTarget
    {
        /// <summary>
        /// 获取状态值
        /// </summary>
        object GetState(string stateKey);

        /// <summary>
        /// 设置状态值
        /// </summary>
        void SetState(string stateKey, object value);

        /// <summary>
        /// 保存原始状态（用于还原）
        /// </summary>
        void SaveOriginal(string stateKey, int sourceId, object originalValue);

        /// <summary>
        /// 还原原始状态
        /// </summary>
        void RestoreOriginal(string stateKey, int sourceId);
    }

    /// <summary>
    /// 状态修改结果。
    /// </summary>
    public readonly struct StateModifyResult
    {
        /// <summary>
        /// 指示示例状态修改是否成功。
        /// </summary>
        public readonly bool Success;
        /// <summary>
        /// 保存失败原因；成功结果不携带错误说明。
        /// </summary>
        public readonly string Error;
        /// <summary>
        /// 保存替换前的状态值，供调用方在需要时恢复。
        /// </summary>
        public readonly object OriginalValue;

        /// <summary>
        /// 保存状态修改结果、错误和原值，不额外校验三者的组合。
        /// </summary>
        public StateModifyResult(bool success, string error, object originalValue)
        {
            Success = success;
            Error = error;
            OriginalValue = originalValue;
        }

        /// <summary>
        /// 构造成功结果并携带可选的原状态值。
        /// </summary>
        public static StateModifyResult Succeeded(object originalValue = null)
            => new(true, null, originalValue);

        /// <summary>
        /// 构造失败结果并保留传入的失败原因。
        /// </summary>
        public static StateModifyResult Failed(string error)
            => new(false, error, null);
    }

    /// <summary>
    /// 状态修改器处理器。
    /// 处理状态的保存和恢复。
    ///
    /// 用法：
    /// ```csharp
    /// var target = new CharacterState();
    /// var handler = new StateModifierHandler(target);
    ///
    /// // 设置状态（保存原始值）
    /// var mod = ModifierData.Custom(
    ///     key: ModifierKey.Create(...),
    ///     op: ModifierOp.Custom,
    ///     customData: CustomModifierData.String("MoveSpeed")
    /// );
    /// mod.Magnitude = MagnitudeStrategyData.Fixed(200f);  // 移动速度设置为 200
    /// handler.Apply(default, mod, context);
    /// ```
    /// </summary>
    public struct StateModifierHandler : IModifierHandler<object>
    {
        private readonly IStateModifierTarget _target;

        /// <summary>
        /// 绑定读取、保存和写入状态的示例目标。
        /// </summary>
        public StateModifierHandler(IStateModifierTarget target)
        {
            _target = target;
        }

        /// <summary>
        /// 以载荷字符串作为状态键，保存并返回原状态，再按当前上下文求值并写入；空键直接返回传入值。
        /// </summary>
        public object Apply(object baseValue, in ModifierData modifier, IModifierContext context)
        {
            var stateKey = modifier.CustomData.StringValue;
            if (string.IsNullOrEmpty(stateKey)) return baseValue;

            /*
             * 保存原始值
             */
            var originalValue = _target?.GetState(stateKey);
            _target?.SaveOriginal(stateKey, modifier.SourceId, originalValue);

            /*
             * 设置新值
             */
            var newValue = modifier.GetMagnitude(context?.Level ?? 1f, context);
            _target?.SetState(stateKey, newValue);

            return originalValue;
        }

        /// <summary>
        /// 相等返回零，空值低于非空值；两个不同的非空对象不提供通用排序。
        /// </summary>
        public int Compare(object a, object b)
        {
            if (a == null && b == null) return 0;
            if (a == null) return -1;
            if (b == null) return 1;
            return a.Equals(b) ? 0 : 1;
        }

        /// <summary>
        /// 取最后一个候选状态；没有候选时返回空引用。
        /// </summary>
        public object Combine(in Span<object> values) => values.Length > 0 ? values[^1] : null;
    }

    /*
     * 技能 ID 修改器示例
     */

    /// <summary>
    /// 技能 ID 修改器处理器。
    /// 用于强制使用特定技能。
    ///
    /// 示例：
    /// ```csharp
    /// var handler = new SkillIdModifierHandler();
    /// var mod = ModifierData.Override(
    ///     key: ModifierKey.Create(...),
    ///     value: 0,
    ///     customData: CustomModifierData.Int(999)  // 强制使用技能 999
    /// );
    /// int skillId = handler.Apply(default, mod, context);
    /// ```
    /// </summary>
    public struct SkillIdModifierHandler : IModifierHandler<int>
    {
        /// <summary>
        /// 仅当运算是覆盖且载荷为整数类型时返回新技能编号，否则保留原值。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Apply(int baseValue, in ModifierData modifier, IModifierContext context)
        {
            if (modifier.Op == ModifierOp.Override && modifier.CustomData.CustomTypeId == 1)
            {
                return modifier.CustomData.IntValue;
            }
            return baseValue;
        }

        /// <summary>
        /// 按技能编号的整数大小比较。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Compare(int a, int b) => a.CompareTo(b);

        /// <summary>
        /// 取第一个候选技能编号；没有候选时返回零。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Combine(in Span<int> values) => values.Length > 0 ? values[0] : 0;
    }

    /*
     * 预制体修改器示例
     */

    /// <summary>
    /// 预制体修改器处理器。
    /// 用于替换技能使用的预制体。
    ///
    /// 示例：
    /// ```csharp
    /// var handler = new PrefabModifierHandler();
    /// var mod = ModifierData.Custom(
    ///     key: ModifierKey.Create(...),
    ///     op: ModifierOp.Override,
    ///     customData: CustomModifierData.String("Assets/Prefabs/CustomBullet.prefab")
    /// );
    /// string prefabPath = handler.Apply(default, mod, context);
    /// ```
    /// </summary>
    public struct PrefabModifierHandler : IModifierHandler<string>
    {
        /// <summary>
        /// 仅接受覆盖运算中的非空路径；不检查资源是否存在。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public string Apply(string baseValue, in ModifierData modifier, IModifierContext context)
        {
            if (modifier.Op == ModifierOp.Override)
            {
                var path = modifier.CustomData.StringValue;
                if (!string.IsNullOrEmpty(path))
                {
                    return path;
                }
            }
            return baseValue;
        }

        /// <summary>
        /// 按序号比较路径，不解析资源地址。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Compare(string a, string b) => string.Compare(a, b, StringComparison.Ordinal);

        /// <summary>
        /// 取第一个候选路径；没有候选时返回空字符串。
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public string Combine(in Span<string> values) => values.Length > 0 ? values[0] : string.Empty;
    }
}
