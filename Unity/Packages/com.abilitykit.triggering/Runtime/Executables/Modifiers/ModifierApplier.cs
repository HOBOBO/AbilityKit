using System;
using AbilityKit.Core.Markers;
using AbilityKit.Modifiers;
using AbilityKit.Triggering.Runtime.Context;

namespace AbilityKit.Triggering.Runtime.Executable
{
    /// <summary>
    /// 修改器应用器接口 - 框架扩展点
    /// 业务包实现此接口来将调度行为的修改器应用到属性系统
    ///
    /// 使用场景：
    /// - DOT（持续伤害）：周期性对目标造成伤害
    /// - HOT（持续治疗）：周期性为目标恢复生命
    /// - 属性增益：周期性增加/减少属性值
    /// </summary>
    public interface IModifierApplier
    {
        /// <summary>
        /// 将一组修饰器交给宿主实现应用并报告结果；目标及来源 ID 由调用方提供。
        /// </summary>
        ModifierApplyResult ApplyModifiers(object target, ReadOnlySpan<ModifierData> modifiers, int sourceId);
    }

    /// <summary>
    /// 修改器应用结果
    /// </summary>
    public readonly struct ModifierApplyResult
    {
        /// <summary>
        /// 表示宿主报告应用成功。
        /// </summary>
        public bool Success { get; }
        /// <summary>
        /// 应用失败时携带的诊断信息。
        /// </summary>
        public string ErrorMessage { get; }
        /// <summary>
        /// 宿主报告的已应用值，不由结果结构计算。
        /// </summary>
        public float AppliedValue { get; }

        /// <summary>
        /// 构造带应用值的成功结果。
        /// </summary>
        public static ModifierApplyResult Succeeded(float appliedValue = 0f)
            => new(true, null, appliedValue);

        /// <summary>
        /// 构造带原因的失败结果，不补偿已发生的写入。
        /// </summary>
        public static ModifierApplyResult Failed(string error)
            => new(false, error, 0f);

        private ModifierApplyResult(bool success, string errorMessage, float appliedValue)
        {
            Success = success;
            ErrorMessage = errorMessage;
            AppliedValue = appliedValue;
        }
    }

    /// <summary>
    /// 标记实现 IModifierApplier 的类型的 Attribute
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class ModifierApplierAttribute : MarkerAttribute
    {
        /// <summary>
        /// 扫描多个修饰器应用器时使用的优先级元数据。
        /// </summary>
        public int Priority { get; }

        /// <summary>
        /// 记录应用器在扫描阶段使用的优先级。
        /// </summary>
        public ModifierApplierAttribute(int priority = 0)
        {
            Priority = priority;
        }
    }

    /// <summary>
    /// 修改器应用器注册表
    /// </summary>
    public sealed class ModifierApplierRegistry
    {
        internal IModifierApplier _defaultApplier;
        private bool _hasDefault;

        /// <summary>
        /// 替换后续应用请求使用的默认实现，不释放旧实例。
        /// </summary>
        public void SetDefault(IModifierApplier applier)
        {
            _defaultApplier = applier;
            _hasDefault = true;
        }

        /// <summary>
        /// 转发给默认应用器；未装配时返回失败，不隐式构造实现。
        /// </summary>
        public ModifierApplyResult Apply(object target, ReadOnlySpan<ModifierData> modifiers, int sourceId)
        {
            if (!_hasDefault || _defaultApplier == null)
                return ModifierApplyResult.Failed("No modifier applier registered");

            return _defaultApplier.ApplyModifiers(target, modifiers, sourceId);
        }

        /// <summary>
        /// 供兼容周期包装复用的默认修饰器应用器注册表。
        /// </summary>
        public static ModifierApplierRegistry Default { get; } = new ModifierApplierRegistry();
    }

    /// <summary>
    /// 可应用修改器的周期行为
    /// 业务包可以使用此类来实现 DOT/HOT 等效果
    /// </summary>
    public class ModifierApplyingPeriodicExecutable : PeriodicExecutable
    {
        /// <summary>
        /// 每次周期执行后尝试应用的修饰器描述序列。
        /// </summary>
        public ModifierData[] Modifiers { get; set; }
        /// <summary>
        /// 向宿主应用器标记修饰器来源的标识。
        /// </summary>
        public int SourceId { get; set; }

        /// <summary>
        /// 创建周期包装器并接入执行后的修饰器应用回调。
        /// </summary>
        public ModifierApplyingPeriodicExecutable()
        {
            OnPeriodExecuted += HandlePeriodExecuted;
        }

        private void HandlePeriodExecuted(ActionContext ctx)
        {
            if (Modifiers == null || Modifiers.Length == 0)
                return;

            var applier = ModifierApplierRegistry.Default._defaultApplier;
            if (applier == null)
                return;

            var target = GetModifierTarget(ctx);
            if (target == null)
                return;

            var result = applier.ApplyModifiers(target, Modifiers, SourceId);
            if (!result.Success)
            {
                OnModifierApplyFailed(ctx, result.ErrorMessage);
            }
            else
            {
                OnModifierApplied(ctx, result.AppliedValue);
            }
        }

        /// <summary>
        /// 由子类选择宿主修饰器目标，默认使用当前动作上下文。
        /// </summary>
        protected virtual object GetModifierTarget(ActionContext ctx)
        {
            return ctx;
        }

        /// <summary>
        /// 应用成功后通知子类实际应用值；基类不追加处理。
        /// </summary>
        protected virtual void OnModifierApplied(ActionContext ctx, float appliedValue)
        {
        }

        /// <summary>
        /// 应用失败后通知子类诊断原因。
        /// </summary>
        protected virtual void OnModifierApplyFailed(ActionContext ctx, string error)
        {
        }
    }
}
