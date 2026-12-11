using System;

namespace AbilityKit.Triggering.Variables.Numeric.Expression
{
    /// <summary>
    /// 默认 RPN 数学函数集合
    /// </summary>
    public static class DefaultNumericRpnFunctions
    {
        /// <summary>
        /// 创建并装配默认数学函数的独立注册表。
        /// </summary>
        public static NumericRpnFunctionRegistry CreateRegistry()
        {
            var r = new NumericRpnFunctionRegistry();
            r.Register(new Abs());
            r.Register(new Min());
            r.Register(new Max());
            r.Register(new Clamp());

            /*
             * 三角函数
             */
            r.Register(new Sin());
            r.Register(new Cos());
            r.Register(new Tan());
            r.Register(new Asin());
            r.Register(new Acos());
            r.Register(new Atan());
            r.Register(new Atan2());

            /*
             * 幂/对数函数
             */
            r.Register(new Pow());
            r.Register(new Sqrt());
            r.Register(new Cbrt());
            r.Register(new Log());
            r.Register(new Log10());
            r.Register(new Log2());
            r.Register(new Exp());

            /*
             * 取整函数
             */
            r.Register(new Floor());
            r.Register(new Ceil());
            r.Register(new Round());
            r.Register(new Trunc());

            /*
             * 其他数学函数
             */
            r.Register(new Sign());
            r.Register(new Fract());
            r.Register(new Lerp());
            r.Register(new Mod());
            r.Register(new Percent());

            return r;
        }

        #region 基础函数

        /// <summary>
        /// 计算数值的绝对值。
        /// </summary>
        private sealed class Abs : INumericRpnFunction
        {
            public string Name => "abs";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                result = Math.Abs(args[0]);
                return true;
            }
        }

        /// <summary>
        /// 在两个值之间选择较小值。
        /// </summary>
        private sealed class Min : INumericRpnFunction
        {
            public string Name => "min";
            public int ArgCount => 2;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 2) return false;
                result = Math.Min(args[0], args[1]);
                return true;
            }
        }

        /// <summary>
        /// 在两个值之间选择较大值。
        /// </summary>
        private sealed class Max : INumericRpnFunction
        {
            public string Name => "max";
            public int ArgCount => 2;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 2) return false;
                result = Math.Max(args[0], args[1]);
                return true;
            }
        }

        /// <summary>
        /// 在指定上下界之间限制输入值。
        /// </summary>
        private sealed class Clamp : INumericRpnFunction
        {
            public string Name => "clamp";
            public int ArgCount => 3;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 3) return false;
                var v = args[0];
                var min = args[1];
                var max = args[2];
                if (min > max) return false;
                if (v < min) v = min;
                if (v > max) v = max;
                result = v;
                return true;
            }
        }

        #endregion

        #region 三角函数

        /// <summary>
        /// 对弧度输入求正弦。
        /// </summary>
        private sealed class Sin : INumericRpnFunction
        {
            public string Name => "sin";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                result = Math.Sin(args[0]);
                return true;
            }
        }

        /// <summary>
        /// 对弧度输入求余弦。
        /// </summary>
        private sealed class Cos : INumericRpnFunction
        {
            public string Name => "cos";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                result = Math.Cos(args[0]);
                return true;
            }
        }

        /// <summary>
        /// 对弧度输入求正切。
        /// </summary>
        private sealed class Tan : INumericRpnFunction
        {
            public string Name => "tan";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                result = Math.Tan(args[0]);
                return true;
            }
        }

        /// <summary>
        /// 求反正弦，角度结果以弧度表示。
        /// </summary>
        private sealed class Asin : INumericRpnFunction
        {
            public string Name => "asin";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                var v = args[0];
                if (v < -1.0 || v > 1.0) return false;
                result = Math.Asin(v);
                return true;
            }
        }

        /// <summary>
        /// 求反余弦，角度结果以弧度表示。
        /// </summary>
        private sealed class Acos : INumericRpnFunction
        {
            public string Name => "acos";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                var v = args[0];
                if (v < -1.0 || v > 1.0) return false;
                result = Math.Acos(v);
                return true;
            }
        }

        /// <summary>
        /// 求反正切，角度结果以弧度表示。
        /// </summary>
        private sealed class Atan : INumericRpnFunction
        {
            public string Name => "atan";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                result = Math.Atan(args[0]);
                return true;
            }
        }

        /// <summary>
        /// 根据有序坐标分量计算带象限的弧度角。
        /// </summary>
        private sealed class Atan2 : INumericRpnFunction
        {
            public string Name => "atan2";
            public int ArgCount => 2;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 2) return false;
                result = Math.Atan2(args[0], args[1]);
                return true;
            }
        }

        #endregion

        #region 幂/对数函数

        /// <summary>
        /// 以第一个输入为底数、第二个输入为指数进行乘方。
        /// </summary>
        private sealed class Pow : INumericRpnFunction
        {
            public string Name => "pow";
            public int ArgCount => 2;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 2) return false;
                result = Math.Pow(args[0], args[1]);
                return true;
            }
        }

        /// <summary>
        /// 计算平方根。
        /// </summary>
        private sealed class Sqrt : INumericRpnFunction
        {
            public string Name => "sqrt";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                if (args[0] < 0.0) return false;
                result = Math.Sqrt(args[0]);
                return true;
            }
        }

        /// <summary>
        /// 计算保留输入符号的立方根。
        /// </summary>
        private sealed class Cbrt : INumericRpnFunction
        {
            public string Name => "cbrt";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                result = Math.Cbrt(args[0]);
                return true;
            }
        }

        /// <summary>
        /// 计算自然对数。
        /// </summary>
        private sealed class Log : INumericRpnFunction
        {
            public string Name => "log";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                if (args[0] <= 0.0) return false;
                result = Math.Log(args[0]);
                return true;
            }
        }

        /// <summary>
        /// 计算以十为底的对数。
        /// </summary>
        private sealed class Log10 : INumericRpnFunction
        {
            public string Name => "log10";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                if (args[0] <= 0.0) return false;
                result = Math.Log10(args[0]);
                return true;
            }
        }

        /// <summary>
        /// 计算以二为底的对数。
        /// </summary>
        private sealed class Log2 : INumericRpnFunction
        {
            public string Name => "log2";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                if (args[0] <= 0.0) return false;
                result = Math.Log(args[0], 2.0);
                return true;
            }
        }

        /// <summary>
        /// 计算以自然常数为底的指数。
        /// </summary>
        private sealed class Exp : INumericRpnFunction
        {
            public string Name => "exp";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                result = Math.Exp(args[0]);
                return true;
            }
        }

        #endregion

        #region 取整函数

        /// <summary>
        /// 向负无穷方向取整。
        /// </summary>
        private sealed class Floor : INumericRpnFunction
        {
            public string Name => "floor";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                result = Math.Floor(args[0]);
                return true;
            }
        }

        /// <summary>
        /// 向正无穷方向取整。
        /// </summary>
        private sealed class Ceil : INumericRpnFunction
        {
            public string Name => "ceil";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                result = Math.Ceiling(args[0]);
                return true;
            }
        }

        /// <summary>
        /// 对数值取最近整数，平局规则由内部数学运算决定。
        /// </summary>
        private sealed class Round : INumericRpnFunction
        {
            public string Name => "round";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                result = Math.Round(args[0]);
                return true;
            }
        }

        /// <summary>
        /// 向零方向截断小数部分。
        /// </summary>
        private sealed class Trunc : INumericRpnFunction
        {
            public string Name => "trunc";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                result = Math.Truncate(args[0]);
                return true;
            }
        }

        #endregion

        #region 其他数学函数

        /// <summary>
        /// 从数值取得符号结果。
        /// </summary>
        private sealed class Sign : INumericRpnFunction
        {
            public string Name => "sign";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                result = Math.Sign(args[0]);
                return true;
            }
        }

        /// <summary>
        /// 取得由输入减去向下取整值所得的小数部分。
        /// </summary>
        private sealed class Fract : INumericRpnFunction
        {
            public string Name => "fract";
            public int ArgCount => 1;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 1) return false;
                result = args[0] - Math.Truncate(args[0]);
                return true;
            }
        }

        /// <summary>
        /// 使用第三个值作为比例，在前两个值间线性插值。
        /// </summary>
        private sealed class Lerp : INumericRpnFunction
        {
            public string Name => "lerp";
            public int ArgCount => 3;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 3) return false;
                var a = args[0];
                var b = args[1];
                var t = args[2];
                result = a + (b - a) * t;
                return true;
            }
        }

        /// <summary>
        /// 计算两个操作数的浮点余数。
        /// </summary>
        private sealed class Mod : INumericRpnFunction
        {
            public string Name => "mod";
            public int ArgCount => 2;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 2) return false;
                if (args[1] == 0.0) return false;
                result = args[0] % args[1];
                return true;
            }
        }

        /// <summary>
        /// 按照表达式的百分数语义计算一个值的指定百分比。
        /// </summary>
        private sealed class Percent : INumericRpnFunction
        {
            public string Name => "percent";
            public int ArgCount => 2;

            public bool TryInvoke(double[] args, out double result)
            {
                result = 0d;
                if (args == null || args.Length != 2) return false;
                if (args[1] == 0.0) return false;
                result = args[0] / args[1];
                return true;
            }
        }

        #endregion
    }
}
