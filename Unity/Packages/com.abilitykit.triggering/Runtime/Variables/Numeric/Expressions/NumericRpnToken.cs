namespace AbilityKit.Triggering.Variables.Numeric.Expression
{
    /// <summary>
    /// 指定令牌需要压入操作数，还是消费栈上操作数产生结果。
    /// </summary>
    public enum NumericRpnTokenKind
    {
        /// <summary>
        /// 压入数值常量。
        /// </summary>
        Number = 0,
        /// <summary>
        /// 解析域和键并压入所得变量值。
        /// </summary>
        Var = 1,
        /// <summary>
        /// 弹出两个操作数并执行加法。
        /// </summary>
        Add = 2,
        /// <summary>
        /// 按原操作数顺序相减。
        /// </summary>
        Sub = 3,
        /// <summary>
        /// 弹出两个操作数并执行乘法。
        /// </summary>
        Mul = 4,
        /// <summary>
        /// 按原操作数顺序相除。
        /// </summary>
        Div = 5,
        /// <summary>
        /// 以指定元数调用已注册函数。
        /// </summary>
        Func = 6
    }

    /// <summary>
    /// 表达式程序中的一个操作数或运算指令，类别决定读取哪些附带数据。
    /// </summary>
    public readonly struct NumericRpnToken
    {
        private NumericRpnToken(NumericRpnTokenKind kind, double number, string domainId, string key, string funcName, int funcArgCount)
        {
            Kind = kind;
            Number = number;
            DomainId = domainId;
            Key = key;
            FuncName = funcName;
            FuncArgCount = funcArgCount;
        }

        /// <summary>
        /// 指定当前令牌的栈操作类型。
        /// </summary>
        public NumericRpnTokenKind Kind { get; }
        /// <summary>
        /// 数值常量令牌压入栈中的值。
        /// </summary>
        public double Number { get; }
        /// <summary>
        /// 变量令牌的解析域标识。
        /// </summary>
        public string DomainId { get; }
        /// <summary>
        /// 变量令牌在解析域中的局部键。
        /// </summary>
        public string Key { get; }
        /// <summary>
        /// 函数令牌用于查找注册项的名称。
        /// </summary>
        public string FuncName { get; }
        /// <summary>
        /// 函数令牌从栈中消费的参数个数。
        /// </summary>
        public int FuncArgCount { get; }

        /// <summary>
        /// 构造携带常量值的操作数令牌。
        /// </summary>
        public static NumericRpnToken NumberToken(double value) => new NumericRpnToken(NumericRpnTokenKind.Number, value, null, null, null, 0);
        /// <summary>
        /// 构造执行期通过域和键取值的令牌。
        /// </summary>
        public static NumericRpnToken VarToken(string domainId, string key) => new NumericRpnToken(NumericRpnTokenKind.Var, 0d, domainId, key, null, 0);
        /// <summary>
        /// 构造二元加法指令。
        /// </summary>
        public static NumericRpnToken AddToken() => new NumericRpnToken(NumericRpnTokenKind.Add, 0d, null, null, null, 0);
        /// <summary>
        /// 构造二元减法指令。
        /// </summary>
        public static NumericRpnToken SubToken() => new NumericRpnToken(NumericRpnTokenKind.Sub, 0d, null, null, null, 0);
        /// <summary>
        /// 构造二元乘法指令。
        /// </summary>
        public static NumericRpnToken MulToken() => new NumericRpnToken(NumericRpnTokenKind.Mul, 0d, null, null, null, 0);
        /// <summary>
        /// 构造二元除法指令。
        /// </summary>
        public static NumericRpnToken DivToken() => new NumericRpnToken(NumericRpnTokenKind.Div, 0d, null, null, null, 0);
        /// <summary>
        /// 构造带函数名与实参个数的调用指令，不在构造时检查注册项。
        /// </summary>
        public static NumericRpnToken FuncToken(string name, int argCount) => new NumericRpnToken(NumericRpnTokenKind.Func, 0d, null, null, name, argCount);
    }
}
