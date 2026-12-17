using System;

namespace AbilityKit.Deterministic
{
    /// <summary>
    /// 提供基于 <see cref="Fixed64"/> 的定点取整、插值及常用数学函数。
    /// 三角函数使用 CORDIC，平方根使用逐位恢复算法，指数与对数在原始整数上作区间归约。
    /// 复用 Fixed64 乘除运算的函数沿用其编译分支的舍入及溢出行为。
    /// </summary>
    public static class DeterministicMath
    {
        /*
         * 数学常量以最接近的 Q32.32 原始值表示。
         */
        private const long PiRawValue = 13493037705L;
        private const long TwoPiRawValue = 26986075409L;
        private const long HalfPiRawValue = 6746518852L;
        private const long ERawValue = 11674931555L;

        /*
         * 预补偿 CORDIC 旋转引入的长度增益，使单位向量的旋转结果可直接用作正余弦。
         */
        private const long CordicGainRawValue = 2608131496L;

        /*
         * 将 ln(2) 的原始值拆成高低两部分；高部清空低 12 位，供指数和对数归约使用。
         */
        private const long Ln2RawValue = 2977044472L;
        private const long Ln2HiRawValue = 2977042432L;
        private const long Ln2LoRawValue = 2040L;

        /*
         * exp(x) 缩放后小于半个原始单位时会舍入为零；用 -34 × ln(2) 作为提前归零阈值。
         */
        private const long ExpSaturationRawValue = -34L * Ln2RawValue;

        private const int ExpTaylorTerms = 12;
        private const int LnAtanhTerms = 10;

        /*
         * 存放 i 从 0 到 31 对应的 atan(2^-i)，各项舍入到最近的 Q32.32 原始值。
         */
        private static readonly long[] AtanPowTable =
        {
            3373259426L, 1991351318L, 1052175346L, 534100635L,
            268086748L, 134174063L, 67103403L, 33553749L,
            16777131L, 8388597L, 4194303L, 2097152L,
            1048576L, 524288L, 262144L, 131072L,
            65536L, 32768L, 16384L, 8192L,
            4096L, 2048L, 1024L, 512L,
            256L, 128L, 64L, 32L,
            16L, 8L, 4L, 2L,
        };

        /// <summary>
        /// 返回以弧度表示的圆周率定点近似值。
        /// </summary>
        public static Fixed64 Pi => Fixed64.FromRaw(PiRawValue);

        /// <summary>
        /// 返回一整周的弧度定点近似值，使用独立舍入的常量。
        /// </summary>
        public static Fixed64 TwoPi => Fixed64.FromRaw(TwoPiRawValue);

        /// <summary>
        /// 返回四分之一周的弧度定点近似值。
        /// </summary>
        public static Fixed64 HalfPi => Fixed64.FromRaw(HalfPiRawValue);

        /// <summary>
        /// 返回自然对数底数的定点近似值。
        /// </summary>
        public static Fixed64 E => Fixed64.FromRaw(ERawValue);

        /// <summary>
        /// 返回绝对值；最小可表示值无法取正，抛出 <see cref="OverflowException"/>。
        /// </summary>
        public static Fixed64 Abs(Fixed64 value)
        {
            if (value.RawValue == long.MinValue)
            {
                throw new OverflowException();
            }

            return value.RawValue < 0 ? Fixed64.FromRaw(-value.RawValue) : value;
        }

        /// <summary>
        /// 返回两个定点数中的较小值。
        /// </summary>
        public static Fixed64 Min(Fixed64 left, Fixed64 right) => left <= right ? left : right;

        /// <summary>
        /// 返回两个定点数中的较大值。
        /// </summary>
        public static Fixed64 Max(Fixed64 left, Fixed64 right) => left >= right ? left : right;

        /// <summary>
        /// 将数值限制在包含端点的区间内；下限大于上限时抛出 <see cref="ArgumentException"/>。
        /// </summary>
        public static Fixed64 Clamp(Fixed64 value, Fixed64 min, Fixed64 max)
        {
            if (min > max)
            {
                throw new ArgumentException("Minimum must be less than or equal to maximum.", nameof(min));
            }

            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }

        /// <summary>
        /// 按比例参数进行线性插值；不限制参数范围，允许外推，中间运算可能溢出。
        /// </summary>
        public static Fixed64 Lerp(Fixed64 from, Fixed64 to, Fixed64 t) => from + ((to - from) * t);

        /// <summary>
        /// 先将比例参数限制在 [0, 1]，再进行线性插值；中间运算仍可能溢出。
        /// </summary>
        public static Fixed64 LerpClamped(Fixed64 from, Fixed64 to, Fixed64 t)
        {
            return Lerp(from, to, Clamp(t, Fixed64.Zero, Fixed64.One));
        }

        /// <summary>
        /// 返回不大于输入的最大整数；负数也向负无穷方向取整。
        /// </summary>
        public static Fixed64 Floor(Fixed64 value)
        {
            return Fixed64.FromRaw(value.RawValue >> Fixed64.FractionalBits << Fixed64.FractionalBits);
        }

        /// <summary>
        /// 返回不小于输入的最小整数；该整数不可表示时抛出 <see cref="OverflowException"/>。
        /// </summary>
        public static Fixed64 Ceiling(Fixed64 value)
        {
            var floorRaw = value.RawValue >> Fixed64.FractionalBits << Fixed64.FractionalBits;
            var ceilingRaw = floorRaw == value.RawValue ? floorRaw : checked(floorRaw + Fixed64.OneRaw);
            return Fixed64.FromRaw(ceilingRaw);
        }

        /// <summary>
        /// 舍入到最近的整数，中点向正无穷方向取整；上界附近的加半运算可能溢出。
        /// </summary>
        public static Fixed64 Round(Fixed64 value)
        {
            return Floor(value + Fixed64.Half);
        }

        /// <summary>
        /// 求平方根并舍入到最近的可表示值。
        /// 负数输入抛出 <see cref="ArgumentOutOfRangeException"/>。
        /// </summary>
        public static Fixed64 Sqrt(Fixed64 value)
        {
            if (value.RawValue < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Square root of a negative fixed-point value is undefined.");
            }

            if (value.RawValue == 0)
            {
                return Fixed64.Zero;
            }

            /*
             * 对放大 2^32 后的原始值逐位开方，得到以 Q32.32 表示的平方根。
             * 将 96 位操作数分组送入恢复式开方，不需要构造宽整数。
             */
            var root = SqrtScaled32((ulong)value.RawValue, out var remainder);

            /*
             * 保持 N = root² + remainder，比较 N 到 root² 和 (root + 1)² 的距离决定是否进位。
             */
            if ((2UL * root + 1UL - remainder) < remainder)
            {
                root += 1UL;
            }

            return Fixed64.FromRaw(checked((long)root));
        }

        /// <summary>
        /// 计算弧度角的正弦近似值；先折叠到 [-π/2, π/2] 再迭代旋转。
        /// </summary>
        public static Fixed64 Sin(Fixed64 angle)
        {
            ReduceForSinCos(angle.RawValue, out var reducedRaw, out var sinSign, out _);
            CordicRotate(reducedRaw, out var sinRaw, out _);
            return Fixed64.FromRaw(sinSign * sinRaw);
        }

        /// <summary>
        /// 计算弧度角的余弦近似值；先归约角度，再恢复原象限的符号。
        /// </summary>
        public static Fixed64 Cos(Fixed64 angle)
        {
            ReduceForSinCos(angle.RawValue, out var reducedRaw, out _, out var cosSign);
            CordicRotate(reducedRaw, out _, out var cosRaw);
            return Fixed64.FromRaw(cosSign * cosRaw);
        }

        /// <summary>
        /// 计算弧度角的正切近似值，以定点正弦除以定点余弦。
        /// 余弦原始值为零时抛出除零异常，商不可表示时抛出溢出异常，不作饱和处理。
        /// </summary>
        public static Fixed64 Tan(Fixed64 angle)
        {
            ReduceForSinCos(angle.RawValue, out var reducedRaw, out var sinSign, out var cosSign);
            CordicRotate(reducedRaw, out var sinRaw, out var cosRaw);
            return Fixed64.FromRaw(sinSign * sinRaw) / Fixed64.FromRaw(cosSign * cosRaw);
        }

        /// <summary>
        /// 计算反正弦近似值，结果以弧度表示；输入不在 [-1, 1] 时抛出 <see cref="ArgumentOutOfRangeException"/>。
        /// </summary>
        public static Fixed64 Asin(Fixed64 value)
        {
            if (value < -Fixed64.One || value > Fixed64.One)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Asin input must be within [-1, 1].");
            }

            return Atan2(value, Sqrt(Fixed64.One - (value * value)));
        }

        /// <summary>
        /// 计算反余弦近似值，结果以弧度表示；输入不在 [-1, 1] 时抛出 <see cref="ArgumentOutOfRangeException"/>。
        /// </summary>
        public static Fixed64 Acos(Fixed64 value)
        {
            return HalfPi - Asin(value);
        }

        /// <summary>
        /// 计算反正切近似值，结果以弧度表示，等价于对纵坐标为输入、横坐标为 1 的向量求角度。
        /// </summary>
        public static Fixed64 Atan(Fixed64 value)
        {
            return Atan2(value, Fixed64.One);
        }

        /// <summary>
        /// 求从正横轴到向量 (x, y) 的有向角，结果以弧度表示。
        /// 零向量返回零；负横轴返回 π，纵轴按方向返回 π/2 或 -π/2。
        /// </summary>
        public static Fixed64 Atan2(Fixed64 y, Fixed64 x)
        {
            if (y.RawValue == 0)
            {
                return x.RawValue >= 0 ? Fixed64.Zero : Pi;
            }

            if (x.RawValue == 0)
            {
                return y.RawValue > 0 ? HalfPi : -HalfPi;
            }

            long result;
            if (x.RawValue > 0)
            {
                if (y.RawValue > 0)
                {
                    result = CordicVectoring(y.RawValue, x.RawValue);
                }
                else
                {
                    result = -CordicVectoring(-y.RawValue, x.RawValue);
                }
            }
            else
            {
                if (y.RawValue > 0)
                {
                    result = PiRawValue - CordicVectoring(y.RawValue, -x.RawValue);
                }
                else
                {
                    result = CordicVectoring(-y.RawValue, -x.RawValue) - PiRawValue;
                }
            }

            return Fixed64.FromRaw(result);
        }

        /// <summary>
        /// 计算自然指数的定点近似值；低于 -34 × ln(2) 的定点阈值时直接返回零。
        /// 归约后使用整数级数，缩放超出表示范围时抛出溢出异常。
        /// </summary>
        public static Fixed64 Exp(Fixed64 value)
        {
            var raw = value.RawValue;
            if (raw < ExpSaturationRawValue)
            {
                return Fixed64.Zero;
            }

            /*
             * 将 x / ln(2) 舍入到最近的整数，中点向上。
             * C# 整数除法向零截断，负数有余数时须再减一以实现向下取整。
             */
            var kScaled = raw + (Ln2RawValue >> 1);
            var kLong = kScaled / Ln2RawValue;
            if (kScaled % Ln2RawValue != 0 && kScaled < 0)
            {
                kLong--;
            }

            var k = (int)kLong;
            if (k >= 62)
            {
                throw new OverflowException("Exp overflows the fixed-point range.");
            }

            /*
             * 分别扣除 ln(2) 高低两部分的整数倍，得到用于级数展开的余量。
             */
            var r = raw - checked(k * Ln2HiRawValue) - checked(k * Ln2LoRawValue);

            /*
             * 在 |r| 约不超过 ln(2)/2 的区间内累加 Taylor 级数，每项以整数舍入。
             */
            var term = r;
            var sum = Fixed64.OneRaw + r;
            for (var n = 2; n <= ExpTaylorTerms; n++)
            {
                term = DivRoundSmall(MulRoundSmall(term, r), n);
                sum += term;
            }

            if (k >= 0)
            {
                /*
                 * 左移不检查溢出，改用带检查的乘法按 2 的幂放大。
                 */
                return Fixed64.FromRaw(checked(sum * (1L << k)));
            }

            return Fixed64.FromRaw(RightShiftRound(sum, -k));
        }

        /// <summary>
        /// 计算自然对数的定点近似值，仅接受正数。
        /// 零或负数抛出 <see cref="ArgumentOutOfRangeException"/>。
        /// </summary>
        public static Fixed64 Ln(Fixed64 value)
        {
            var raw = value.RawValue;
            if (raw <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Natural log requires a positive fixed-point value.");
            }

            var e = 0;
            while (raw >= (Fixed64.OneRaw << 1))
            {
                raw >>= 1;
                e++;
            }

            while (raw < Fixed64.OneRaw)
            {
                raw <<= 1;
                e--;
            }

            /*
             * 将输入归约为 f × 2^e；f 在 [1, 2) 内，用 u = (f - 1) / (f + 1) 的反双曲正切级数计算 ln(f)。
             */
            var u = DivPow2Round(raw - Fixed64.OneRaw, raw + Fixed64.OneRaw);
            var uSquared = MulRoundSmall(u, u);
            var term = u;
            var sum = u;
            for (var k = 1; k <= LnAtanhTerms; k++)
            {
                term = MulRoundSmall(term, uSquared);
                sum += DivRoundSmall(term, 2 * k + 1);
            }

            var twoAtanh = checked(sum + sum);
            return Fixed64.FromRaw(checked(twoAtanh + e * Ln2HiRawValue + e * Ln2LoRawValue));
        }

        /// <summary>
        /// 计算定点幂；零底且指数为零时返回一，正指数时返回零，负指数时抛出除零异常。
        /// 负底仅接受整数指数；非整数指数经自然对数和指数函数求近似值。
        /// 整数指数在 [-2147483647, 2147483647] 内，先计算绝对指数的幂，负指数再取倒数。
        /// 因此即使最终结果在表示范围内，中间运算也可能溢出。
        /// </summary>
        public static Fixed64 Pow(Fixed64 baseValue, Fixed64 exponent)
        {
            var baseRaw = baseValue.RawValue;
            var exponentRaw = exponent.RawValue;
            if (baseRaw == 0)
            {
                if (exponentRaw > 0)
                {
                    return Fixed64.Zero;
                }

                if (exponentRaw == 0)
                {
                    return Fixed64.One;
                }

                throw new DivideByZeroException("Zero base with a negative exponent has no fixed-point value.");
            }

            var hasIntegerExponent = exponentRaw % Fixed64.OneRaw == 0;
            if (baseRaw < 0 && !hasIntegerExponent)
            {
                throw new ArgumentOutOfRangeException(nameof(baseValue), "A negative base requires an integer exponent.");
            }

            if (hasIntegerExponent)
            {
                var integerExponent = exponent.ToInt64();
                if (integerExponent < -int.MaxValue || integerExponent > int.MaxValue)
                {
                    throw new OverflowException("Integer exponent is outside the supported int32 range.");
                }

                var magnitudeRaw = IntegerPowRaw(baseRaw < 0 ? checked(-baseRaw) : baseRaw, (int)Math.Abs(integerExponent));
                var negativeResult = baseRaw < 0 && (Math.Abs(integerExponent) & 1L) == 1L;
                if (integerExponent >= 0)
                {
                    return Fixed64.FromRaw(negativeResult ? checked(-magnitudeRaw) : magnitudeRaw);
                }

                /*
                 * 负整数指数需要计算按原始单位舍入的 2^64 / m。
                 * 先除 2^63，再倍增商并处理余数，避免构造无法用 ulong 表示的 2^64。
                 */
                if (magnitudeRaw <= 1)
                {
                    /*
                     * 幂先舍入为零或一个原始单位时，无法用正 Q32.32 表示倒数。
                     */
                    throw new OverflowException("Pow with a negative exponent overflows the fixed-point range.");
                }

                var denominator = (ulong)magnitudeRaw;
                var quotient63 = 0x8000000000000000UL / denominator;
                var remainder63 = 0x8000000000000000UL % denominator;
                var doubled = remainder63 * 2UL;
                var resultRaw = quotient63 * 2UL + doubled / denominator;
                if (doubled % denominator * 2UL >= denominator)
                {
                    resultRaw += 1UL;
                }

                return Fixed64.FromRaw(checked((long)resultRaw) * (negativeResult ? -1L : 1L));
            }

            var scaledRaw = MulRaw128Round(exponentRaw, Ln(Fixed64.FromRaw(baseRaw)).RawValue);
            return Exp(Fixed64.FromRaw(scaledRaw));
        }

        private static void ReduceForSinCos(long raw, out long reducedRaw, out long sinSign, out long cosSign)
        {
            var wrapped = raw % TwoPiRawValue;
            if (wrapped < -PiRawValue)
            {
                wrapped += TwoPiRawValue;
            }
            else if (wrapped >= PiRawValue)
            {
                wrapped -= TwoPiRawValue;
            }

            sinSign = 1L;
            cosSign = 1L;
            if (wrapped > HalfPiRawValue)
            {
                /*
                 * 将第二象限折叠到第一象限，保留正弦符号并反转余弦符号。
                 */
                reducedRaw = PiRawValue - wrapped;
                cosSign = -1L;
            }
            else if (wrapped < -HalfPiRawValue)
            {
                /*
                 * 将第三象限折叠到第一象限，正弦与余弦都取反。
                 */
                reducedRaw = PiRawValue + wrapped;
                sinSign = -1L;
                cosSign = -1L;
            }
            else
            {
                reducedRaw = wrapped;
            }
        }

        private static void CordicRotate(long angleRaw, out long sinRaw, out long cosRaw)
        {
            /*
             * 旋转模式预置长度增益补偿；迭代角度表覆盖归约后的 [-π/2, π/2] 区间。
             */
            var x = CordicGainRawValue;
            var y = 0L;
            var z = angleRaw;
            var table = AtanPowTable;
            for (var i = 0; i < table.Length; i++)
            {
                var xStep = y >> i;
                var yStep = x >> i;
                if (z >= 0)
                {
                    x -= xStep;
                    y += yStep;
                    z -= table[i];
                }
                else
                {
                    x += xStep;
                    y -= yStep;
                    z += table[i];
                }
            }

            sinRaw = y;
            cosRaw = x;
        }

        private static long CordicVectoring(long yRaw, long xRaw)
        {
            /*
             * 向量模式在第一象限求角度；调用方负责恢复原象限。
             */
            var x = xRaw;
            var y = yRaw;

            /*
             * 同时缩小两坐标，为 CORDIC 迭代增加的向量长度预留整数位。
             */
            while (x >= (1L << 58) || y >= (1L << 58))
            {
                x >>= 1;
                y >>= 1;
            }

            var angle = 0L;
            var table = AtanPowTable;
            for (var i = 0; i < table.Length; i++)
            {
                var xStep = y >> i;
                var yStep = x >> i;
                if (y >= 0)
                {
                    x += xStep;
                    y -= yStep;
                    angle += table[i];
                }
                else
                {
                    x -= xStep;
                    y += yStep;
                    angle -= table[i];
                }
            }

            return angle;
        }

        /// <summary>
        /// 对左移 32 位后的 96 位操作数逐位开方，返回向下取整的整数根。
        /// <paramref name="remainder"/> 输出操作数与整数根平方的差。
        /// </summary>
        private static ulong SqrtScaled32(ulong value, out ulong remainder)
        {
            ulong root = 0UL;
            ulong rem = 0UL;

            for (var shift = 62; shift >= 0; shift -= 2)
            {
                SqrtStep(ref rem, ref root, (value >> shift) & 3UL);
            }

            for (var i = 0; i < 16; i++)
            {
                SqrtStep(ref rem, ref root, 0UL);
            }

            remainder = rem;
            return root;
        }

        private static void SqrtStep(ref ulong rem, ref ulong root, ulong pair)
        {
            rem = (rem << 2) | pair;
            root <<= 1;
            var trial = (root << 1) + 1UL;
            if (rem >= trial)
            {
                rem -= trial;
                root += 1UL;
            }
        }

        /*
         * 指数、对数和幂的辅助运算直接使用原始整数并显式舍入，绕开 Fixed64 乘除的编译分支。
         */

        /// <summary>
        /// 相乘的两个原始值绝对值均小于 2^31，乘积可直接用 64 位整数承载。
        /// 将乘积右移到 Q32.32，中点向正无穷方向舍入。
        /// </summary>
        private static long MulRoundSmall(long leftRaw, long rightRaw)
        {
            return checked(leftRaw * rightRaw + (1L << (Fixed64.FractionalBits - 1))) >> Fixed64.FractionalBits;
        }

        /// <summary>
        /// 用较小的正整数除原始值，舍入到最近的整数，中点远离零。
        /// </summary>
        private static long DivRoundSmall(long numeratorRaw, int divisor)
        {
            return numeratorRaw >= 0
                ? (numeratorRaw + (divisor >> 1)) / divisor
                : (numeratorRaw - (divisor >> 1)) / divisor;
        }

        /// <summary>
        /// 对归约后的对数分子按 Q32.32 缩放，再用无符号整数计算舍入商。
        /// 用于计算 u = (f - 1) / (f + 1)。
        /// </summary>
        private static long DivPow2Round(long numeratorRaw, long denominatorRaw)
        {
            return (long)((((ulong)numeratorRaw << Fixed64.FractionalBits) + ((ulong)denominatorRaw >> 1))
                / (ulong)denominatorRaw);
        }

        /// <summary>
        /// 将原始值算术右移 1 到 62 位，舍入到最近的整数，中点向正无穷方向取整。
        /// </summary>
        private static long RightShiftRound(long valueRaw, int shift)
        {
            return (valueRaw + (1L << (shift - 1))) >> shift;
        }

        /// <summary>
        /// 使用平方乘法计算非负整数次幂，避免逐次相乘；中间乘积超出范围时抛出异常。
        /// </summary>
        private static long IntegerPowRaw(long baseRaw, int exponent)
        {
            var result = Fixed64.OneRaw;
            var factor = baseRaw;
            while (exponent > 0)
            {
                if ((exponent & 1) == 1)
                {
                    result = MulRaw128Round(result, factor);
                }

                factor = exponent > 1 ? MulRaw128Round(factor, factor) : factor;
                exponent >>= 1;
            }

            return result;
        }

        /// <summary>
        /// 将两个无符号幅值拆成 32 位分量计算宽乘积，再缩放并恢复符号。
        /// 中点远离零；取幅值和转换结果均受有符号 64 位范围限制。
        /// </summary>
        private static long MulRaw128Round(long leftRaw, long rightRaw)
        {
            var negative = leftRaw < 0 ^ rightRaw < 0;
            var left = (ulong)(leftRaw < 0 ? checked(-leftRaw) : leftRaw);
            var right = (ulong)(rightRaw < 0 ? checked(-rightRaw) : rightRaw);

            var leftLow = left & 0xFFFFFFFFUL;
            var leftHigh = left >> 32;
            var rightLow = right & 0xFFFFFFFFUL;
            var rightHigh = right >> 32;

            var lowLow = leftLow * rightLow;
            var lowHigh = leftLow * rightHigh;
            var highLow = leftHigh * rightLow;
            var highHigh = leftHigh * rightHigh;

            var carry = ((lowHigh & 0xFFFFFFFFUL) + (highLow & 0xFFFFFFFFUL) + (lowLow >> 32)) >> 32;
            var high = highHigh + (lowHigh >> 32) + (highLow >> 32) + carry;
            var low = (lowHigh << 32) + (highLow << 32) + lowLow;

            var resultHigh = high >> 32;
            if (resultHigh != 0UL)
            {
                throw new OverflowException("Fixed-point product overflows the 64-bit raw range.");
            }

            var magnitude = (high << 32) | (low >> 32);
            if ((low & 0x80000000UL) != 0UL)
            {
                magnitude += 1UL;
            }

            return negative ? checked(-(long)magnitude) : checked((long)magnitude);
        }
    }
}
