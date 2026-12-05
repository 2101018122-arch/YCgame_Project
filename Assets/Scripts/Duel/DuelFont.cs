using UnityEngine;

namespace Duel
{
    /// <summary>中文字体：优先系统字体，取不到再退回 Arial。全部走动态字体，无需字体资产。</summary>
    public static class DuelFont
    {
        static Font cached;

        public static Font Get()
        {
            if (cached != null) return cached;

            string[] candidates =
            {
                "Microsoft YaHei UI", "Microsoft YaHei", "微软雅黑",
                "SimHei", "黑体", "SimSun", "Noto Sans CJK SC", "Source Han Sans SC",
                "Arial Unicode MS", "Arial"
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                Font font = Font.CreateDynamicFontFromOSFont(candidates[i], 48);
                if (font != null)
                {
                    cached = font;
                    return cached;
                }
            }

            cached = Font.CreateDynamicFontFromOSFont("Arial", 48);
            return cached;
        }
    }
}
