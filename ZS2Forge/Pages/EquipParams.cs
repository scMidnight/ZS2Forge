namespace ZS2Forge.Pages
{
    /// <summary>
    /// 装备 params[0..7] 的名称。
    /// 数据来自 equip-param-diag.js：用母版描述里的「物理攻击:88」这类行反推索引，
    /// 八个槽的标签和票数都是压倒性的（637/1412 这类量级），没有歧义。
    /// </summary>
    public static class EquipParams
    {
        public static readonly string[] Names =
        {
            "生命值", "魔法值", "物理攻击", "物理防御",
            "魔法攻击", "魔法防御", "速度", "治疗效果"
        };

        public static string NameOf(int index)
            => index >= 0 && index < Names.Length ? Names[index] : "参数" + index;

        public static int Count => Names.Length;
    }
}
