using System;
using AbilityKit.Dataflow;

namespace AbilityKit.Combat
{
    /// <summary>
    /// 组合伤害计算阶段；使用内建阶段时必须传入伤害上下文以累计结果。
    /// </summary>
    public class DamageCalculationPipeline : DataflowPipeline<DamageRequest, DamageResult>
    {
        /// <summary>
        /// 按验证、暴击、基础伤害、加成、抗性、最终伤害和溢出结算的顺序创建默认管线。
        /// </summary>
        public static DamageCalculationPipeline CreateDefault()
        {
            var pipeline = new DamageCalculationPipeline();

            pipeline.AddProcessor(new ValidateDamageProcessor());
            pipeline.AddProcessor(new CalculateCriticalProcessor());
            pipeline.AddProcessor(new CalculateBaseDamageProcessor());
            pipeline.AddProcessor(new ApplyDamageBonusProcessor());
            pipeline.AddProcessor(new ApplyArmorReductionProcessor());
            pipeline.AddProcessor(new ApplyMagicResistReductionProcessor());
            pipeline.AddProcessor(new CalculateFinalDamageProcessor());
            pipeline.AddProcessor(new CalculateOverkillProcessor());

            return pipeline;
        }
    }

    /// <summary>
    /// 伤害计算相关的数据槽位
    /// 使用强类型槽位避免魔法字符串
    /// </summary>
    public static class DamageSlots
    {
        /// <summary>
        /// 暴击几率
        /// </summary>
        public static readonly DataflowSlot<float> CritChance = new DataflowSlot<float>("Damage_CritChance");

        /// <summary>
        /// 暴击倍数
        /// </summary>
        public static readonly DataflowSlot<float> CritMultiplier = new DataflowSlot<float>("Damage_CritMultiplier", 1.5f);

        /// <summary>
        /// 暴击判定随机值，范围建议为 0..1。默认 1 表示不触发暴击。
        /// </summary>
        public static readonly DataflowSlot<float> CritRoll = new DataflowSlot<float>("Damage_CritRoll", 1f);

        /// <summary>
        /// 伤害加成百分比
        /// </summary>
        public static readonly DataflowSlot<float> DamageBonusPercent = new DataflowSlot<float>("Damage_BonusPercent");

        /// <summary>
        /// 伤害加成固定值
        /// </summary>
        public static readonly DataflowSlot<float> DamageBonusFlat = new DataflowSlot<float>("Damage_BonusFlat");

        /// <summary>
        /// 护甲穿透固定值
        /// </summary>
        public static readonly DataflowSlot<float> ArmorPenetration = new DataflowSlot<float>("Damage_ArmorPenetration");

        /// <summary>
        /// 护甲穿透百分比
        /// </summary>
        public static readonly DataflowSlot<float> ArmorPenetrationPercent = new DataflowSlot<float>("Damage_ArmorPenetrationPercent");

        /// <summary>
        /// 魔抗穿透固定值
        /// </summary>
        public static readonly DataflowSlot<float> MagicResistPenetration = new DataflowSlot<float>("Damage_MagicResistPenetration");

        /// <summary>
        /// 魔抗穿透百分比
        /// </summary>
        public static readonly DataflowSlot<float> MagicResistPenetrationPercent = new DataflowSlot<float>("Damage_MagicResistPenetrationPercent");

        /// <summary>
        /// 目标护盾值
        /// </summary>
        public static readonly DataflowSlot<float> TargetShield = new DataflowSlot<float>("Damage_TargetShield");
    }

    /// <summary>
    /// 伤害计算器接口
    /// 定义伤害处理器的行为
    /// </summary>
    public interface IDamageProcessor : IDataflowProcessor<DamageRequest, DamageResult>
    {
    }

    /// <summary>
    /// 使用同一个伤害上下文读取并写回阶段结果，避免不同阶段独立计算。
    /// </summary>
    public abstract class DamageProcessor : DataflowProcessor<DamageRequest, DamageResult>, IDamageProcessor
    {
        /// <summary>
        /// 校验伤害上下文后执行阶段；类型错误时不调用任何阶段钩子。
        /// </summary>
        /// <exception cref="ArgumentNullException">直接调用时没有传入上下文。</exception>
        /// <exception cref="ArgumentException">上下文不是 <see cref="DamageCalculationContext"/>。</exception>
        public override DamageResult Process(DamageRequest input, IDataflowContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (context is not DamageCalculationContext)
                throw new ArgumentException("Damage processors require a DamageCalculationContext.", nameof(context));

            return base.Process(input, context);
        }

        /// <summary>
        /// 读取当前累计结果，并将请求字段绑定回本阶段接收的输入。
        /// </summary>
        protected static DamageResult GetCurrentResult(DamageRequest input, IDataflowContext context)
        {
            var result = ((DamageCalculationContext)context).Result;
            result.Request = input;
            return result;
        }

        /// <summary>
        /// 将本阶段输出写回上下文，供后续阶段读取。
        /// </summary>
        protected override void OnAfterProcess(DamageRequest input, IDataflowContext context, DamageResult result)
        {
            base.OnAfterProcess(input, context, result);
            ((DamageCalculationContext)context).Result = result;
        }
    }

    /// <summary>
    /// 验证伤害请求处理器
    /// </summary>
    public class ValidateDamageProcessor : DamageProcessor
    {
        /// <summary>
        /// 缺少攻击者、目标或有效基础伤害时中断，保留请求供诊断。
        /// </summary>
        protected override DamageResult OnProcess(DamageRequest input, IDataflowContext context)
        {
            var result = GetCurrentResult(input, context);

            if (input.Attacker == null)
            {
                context.Abort();
                return result;
            }

            if (input.Target == null)
            {
                context.Abort();
                return result;
            }

            if (input.BaseValue <= 0 && !IsDot(input))
            {
                context.Abort();
                return result;
            }

            return result;
        }

        private static bool IsDot(DamageRequest request)
        {
            return (request.Flags & DamageFlags.DamageOverTime) != 0 && request.BaseValue > 0;
        }
    }

    /// <summary>
    /// 计算暴击处理器
    /// </summary>
    public class CalculateCriticalProcessor : DamageProcessor
    {
        /// <summary>
        /// 依据注入的暴击判定值和概率更新本阶段输出的暴击标记及倍率。
        /// </summary>
        protected override DamageResult OnProcess(DamageRequest input, IDataflowContext context)
        {
            var result = GetCurrentResult(input, context);

            var critChance = context.GetData(DamageSlots.CritChance);
            var critMultiplier = context.GetData(DamageSlots.CritMultiplier);
            var critRoll = context.GetData(DamageSlots.CritRoll);

            /*
             * 随机判定值由调用方注入，处理器不自行取随机数。
             */
            if (critChance > 0 && critRoll < critChance)
            {
                result.Request.Flags |= DamageFlags.Critical;
                result.CriticalMultiplier = critMultiplier;
            }
            else
            {
                result.CriticalMultiplier = 1f;
            }

            return result;
        }
    }

    /// <summary>
    /// 计算基础伤害处理器
    /// </summary>
    public class CalculateBaseDamageProcessor : DamageProcessor
    {
        /// <summary>
        /// 以请求基础值为起点，按伤害类型叠加攻击力，并在结果带暴击标记时应用倍率。
        /// </summary>
        protected override DamageResult OnProcess(DamageRequest input, IDataflowContext context)
        {
            var result = GetCurrentResult(input, context);
            var damageContext = (DamageCalculationContext)context;
            result.RawDamage = input.BaseValue;
            result.PreArmorDamage = input.BaseValue;

            if (input.DamageType == DamageType.Physical)
            {
                result.RawDamage += damageContext.AttackerPhysicalDamage;
                result.PreArmorDamage = result.RawDamage;
            }
            else if (input.DamageType == DamageType.Magic)
            {
                result.RawDamage += damageContext.AttackerMagicDamage;
                result.PreArmorDamage = result.RawDamage;
            }

            if (result.IsCritical)
            {
                result.RawDamage *= result.CriticalMultiplier;
                result.PreArmorDamage = result.RawDamage;
            }

            return result;
        }
    }

    /// <summary>
    /// 应用伤害加成处理器
    /// </summary>
    public class ApplyDamageBonusProcessor : DamageProcessor
    {
        /// <summary>
        /// 先按比例再按固定值追加伤害，并累计到加成诊断字段。
        /// </summary>
        protected override DamageResult OnProcess(DamageRequest input, IDataflowContext context)
        {
            var result = GetCurrentResult(input, context);

            var bonusPercent = context.GetData(DamageSlots.DamageBonusPercent);
            var bonusFlat = context.GetData(DamageSlots.DamageBonusFlat);

            if (bonusPercent != 0)
            {
                result.BonusDamage = result.RawDamage * bonusPercent;
                result.RawDamage += result.BonusDamage;
            }

            if (bonusFlat != 0)
            {
                result.RawDamage += bonusFlat;
                result.BonusDamage += bonusFlat;
            }

            return result;
        }
    }

    /// <summary>
    /// 应用护甲减免处理器
    /// </summary>
    public class ApplyArmorReductionProcessor : DamageProcessor
    {
        /// <summary>
        /// 只对物理伤害应用护甲与穿透计算，不改动其他伤害类型的结果。
        /// </summary>
        protected override DamageResult OnProcess(DamageRequest input, IDataflowContext context)
        {
            var result = GetCurrentResult(input, context);

            if (input.DamageType != DamageType.Physical)
            {
                return result;
            }

            var damageContext = (DamageCalculationContext)context;
            var penetration = context.GetData(DamageSlots.ArmorPenetration);
            var percentPenetration = context.GetData(DamageSlots.ArmorPenetrationPercent);

            var effectiveArmor = damageContext.TargetArmor;
            if (percentPenetration > 0)
            {
                effectiveArmor *= (1f - percentPenetration);
            }
            effectiveArmor -= penetration;
            effectiveArmor = Math.Max(0, effectiveArmor);

            var reduction = effectiveArmor / (100f + effectiveArmor);
            result.ArmorReduction = result.RawDamage * reduction;
            result.RawDamage *= (1f - reduction);

            return result;
        }
    }

    /// <summary>
    /// 应用魔抗减免处理器
    /// </summary>
    public class ApplyMagicResistReductionProcessor : DamageProcessor
    {
        /// <summary>
        /// 只对魔法伤害应用魔抗与穿透计算，不改动其他伤害类型的结果。
        /// </summary>
        protected override DamageResult OnProcess(DamageRequest input, IDataflowContext context)
        {
            var result = GetCurrentResult(input, context);

            if (input.DamageType != DamageType.Magic)
            {
                return result;
            }

            var damageContext = (DamageCalculationContext)context;
            var penetration = context.GetData(DamageSlots.MagicResistPenetration);
            var percentPenetration = context.GetData(DamageSlots.MagicResistPenetrationPercent);

            var effectiveResist = damageContext.TargetMagicResist;
            if (percentPenetration > 0)
            {
                effectiveResist *= (1f - percentPenetration);
            }
            effectiveResist -= penetration;
            effectiveResist = Math.Max(0, effectiveResist);

            var reduction = effectiveResist / (100f + effectiveResist);
            result.ResistReduction = result.RawDamage * reduction;
            result.RawDamage *= (1f - reduction);

            return result;
        }
    }

    /// <summary>
    /// 计算最终伤害处理器
    /// </summary>
    public class CalculateFinalDamageProcessor : DamageProcessor
    {
        /// <summary>
        /// 将已累计的伤害向下取整，作为最终伤害计算值。
        /// </summary>
        protected override DamageResult OnProcess(DamageRequest input, IDataflowContext context)
        {
            var result = GetCurrentResult(input, context);

            result.FinalDamage = (float)Math.Floor(result.RawDamage);

            return result;
        }
    }

    /// <summary>
    /// 计算溢出伤害处理器
    /// </summary>
    public class CalculateOverkillProcessor : DamageProcessor
    {
        /// <summary>
        /// 依据生命与护盾输入派生溢出、护盾及实际伤害字段，不提交生命变化。
        /// </summary>
        protected override DamageResult OnProcess(DamageRequest input, IDataflowContext context)
        {
            var result = GetCurrentResult(input, context);
            var damageContext = (DamageCalculationContext)context;

            if (damageContext.TargetCurrentHealth > 0)
            {
                if (result.FinalDamage > damageContext.TargetCurrentHealth)
                {
                    result.Overkill = result.FinalDamage - damageContext.TargetCurrentHealth;
                    result.ActualDamage = damageContext.TargetCurrentHealth;
                }
                else
                {
                    result.ActualDamage = result.FinalDamage;
                }

                var targetShield = context.GetData(DamageSlots.TargetShield);
                if (targetShield > 0)
                {
                    if (result.FinalDamage <= targetShield)
                    {
                        result.ShieldDamage = result.FinalDamage;
                        result.ActualDamage = 0;
                    }
                    else
                    {
                        result.ShieldDamage = targetShield;
                        result.ActualDamage = result.FinalDamage - targetShield;
                    }
                }
            }
            else
            {
                result.ActualDamage = result.FinalDamage;
            }

            return result;
        }
    }
}
