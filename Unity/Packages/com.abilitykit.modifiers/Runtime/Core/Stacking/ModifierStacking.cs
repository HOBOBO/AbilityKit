using System;

namespace AbilityKit.Modifiers
{
    /// <summary>
    /// 叠加类型。
    /// </summary>
    public enum StackingType : byte
    {
        /// <summary>
        /// 独占：组内保留一个代表条目；压入前仍须通过容量检查。
        /// </summary>
        Exclusive = 0,

        /// <summary>
        /// 聚合：保留同一代表条目，以层数表示多份叠加，不单独保存每份的来源。
        /// </summary>
        Aggregate = 1,
    }

    /// <summary>
    /// 叠加组。
    /// 用于管理同类修改器的叠加逻辑。
    ///
    /// 对标 GAS 的 FGameplayEffectStackingModule。
    ///
    /// 设计原则：
    /// - 独立于 ModifierData，叠加逻辑由业务层决定
    /// - 这里只提供计算逻辑：如何合并多个叠加条目
    /// - 存储由业务层负责（可以用 List、Dictionary 或 ECS Component）
    /// </summary>
    public struct ModifierStacking
    {
        /// <summary>
        /// 叠加组配置
        /// </summary>
        public StackingConfig Config;

        /// <summary>
        /// 当前叠加层数
        /// </summary>
        public int StackCount;

        /// <summary>
        /// 单个叠加条目的数据
        /// </summary>
        public ModifierData Entry;

        #region 工厂方法

        /// <summary>
        /// 创建聚合叠加组
        /// </summary>
        public static ModifierStacking CreateAggregate(
            ModifierKey stackKey,
            int maxStack = 1,
            int initialCount = 1,
            ModifierData? entry = null)
        {
            return new ModifierStacking
            {
                Config = new StackingConfig
                {
                    Type = StackingType.Aggregate,
                    StackKey = stackKey,
                    MaxStackCount = maxStack
                },
                StackCount = initialCount,
                Entry = entry ?? default
            };
        }

        /// <summary>
        /// 创建独占叠加组
        /// </summary>
        public static ModifierStacking CreateExclusive(
            ModifierKey stackKey,
            ModifierData? entry = null)
        {
            return new ModifierStacking
            {
                Config = new StackingConfig
                {
                    Type = StackingType.Exclusive,
                    StackKey = stackKey,
                    MaxStackCount = 1
                },
                StackCount = 1,
                Entry = entry ?? default
            };
        }

        #endregion

        #region 叠加操作

        /// <summary>
        /// 达到上限时不写入。未满时，独占模式写入新条目并将层数设为一；聚合模式只增加层数。
        /// </summary>
        /// <param name="newEntry">新的叠加条目</param>
        /// <returns>是否成功添加</returns>
        public bool TryPush(in ModifierData newEntry)
        {
            if (StackCount >= Config.MaxStackCount)
                return false;

            if (Config.Type == StackingType.Exclusive)
            {
                /*
                 * 独占模式：直接替换
                 */
                Entry = newEntry;
                StackCount = 1;
                return true;
            }
            else
            {
                /*
                 * 聚合模式：叠加层数
                 */
                StackCount++;
                return true;
            }
        }

        /// <summary>
        /// 移除一层；独占模式同时清空代表条目。
        /// </summary>
        /// <returns>移除后是否仍有剩余层数；原来已空时也返回假。</returns>
        public bool TryPop()
        {
            if (StackCount <= 0)
                return false;

            StackCount--;

            if (Config.Type == StackingType.Exclusive)
                Entry = default;

            return StackCount > 0;
        }

        /// <summary>
        /// 清空所有叠加
        /// </summary>
        public void Clear()
        {
            StackCount = 0;
            Entry = default;
        }

        #endregion

        #region 计算

        /// <summary>
        /// 将代表条目写入目标缓冲区；独占模式有层数时要求至少一个槽位，聚合模式最多写满缓冲区。
        /// </summary>
        /// <param name="results">预分配的数组</param>
        /// <returns>逻辑条目数；聚合模式缓冲区不足时可能大于实际写入数。</returns>
        public int ExpandTo(Span<ModifierData> results)
        {
            if (StackCount == 0)
                return 0;

            if (Config.Type == StackingType.Exclusive)
            {
                results[0] = Entry;
                return 1;
            }

            /*
             * Aggregate: 重复 StackCount 次
             */
            for (int i = 0; i < StackCount && i < results.Length; i++)
            {
                results[i] = Entry;
            }

            return StackCount;
        }

        /// <summary>
        /// 用代表条目的量值乘以层数计算累计量，再按运算处理基值；乘法不按层数连乘。
        /// 无层数时保留基值；覆盖运算使用单层量值，不乘层数。
        /// </summary>
        public float CalculateStackedValue(float baseValue)
        {
            if (StackCount == 0 || Entry.Op == ModifierOp.Override)
                return StackCount > 0 ? Entry.GetMagnitude() : baseValue;

            /*
             * 叠加计算：层数 × 单层值
             */
            float stackedValue = Entry.GetMagnitude() * StackCount;

            return Entry.Op switch
            {
                ModifierOp.Add => baseValue + stackedValue,
                ModifierOp.Mul => baseValue * stackedValue,
                ModifierOp.PercentAdd => baseValue * (1f + stackedValue),
                _ => baseValue
            };
        }

        #endregion
    }

    /// <summary>
    /// 叠加配置
    /// </summary>
    [Serializable]
    public struct StackingConfig
    {
        /// <summary>
        /// 叠加类型
        /// </summary>
        public StackingType Type;

        /// <summary>
        /// 叠加标识键（用于区分不同的叠加组）
        /// </summary>
        public ModifierKey StackKey;

        /// <summary>
        /// 最大叠加层数
        /// </summary>
        public int MaxStackCount;

        /// <summary>
        /// 衰减配置（可选）
        /// </summary>
        public DecayConfig? Decay;

        /// <summary>
        /// 以文字显示叠层类型、组键与最大层数，仅用于诊断。
        /// </summary>
        public override string ToString()
            => $"{Type}[{StackKey}] x{MaxStackCount}";
    }

    /// <summary>
    /// 衰减配置
    /// </summary>
    [Serializable]
    public struct DecayConfig
    {
        /// <summary>
        /// 是否在持续时间结束后自动衰减
        /// </summary>
        public bool AutoDecay;

        /// <summary>
        /// 每层衰减时间（秒）。0 表示不自动衰减。
        /// </summary>
        public float DecayPerStackDuration;

        /// <summary>
        /// 每层衰减时减少的叠加数
        /// </summary>
        public int DecayPerStackCount;

        /// <summary>
        /// 是否完全移除（true）或保留 1 层（false）
        /// </summary>
        public bool RemoveOnFullDecay;
    }
}
