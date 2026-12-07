// Diva Ex Machina - 10 m 積木城市：Texture 資料夾的匯入設定（Source 子資料夾除外）。
// *_detail.png：明暗貼圖，DEM/Building 把它當數值（0.5 = 不變）用，所以關掉 sRGB，不然 0.5 會被當成顏色轉成 0.21。
// *_normal.png：法線貼圖。
using UnityEditor;
using UnityEngine;

namespace DivaExMachina.City10
{
    public class City10TextureImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            string p = assetPath.Replace('\\', '/');
            if (!p.StartsWith(City10Baker.Root + "/Texture/") || p.Contains("/Source/")) return;
            var ti = (TextureImporter)assetImporter;
            if (p.EndsWith("_detail.png"))
            {
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = false;
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.mipmapEnabled = true;
                ti.anisoLevel = 4;
            }
            else if (p.EndsWith("_normal.png"))
            {
                ti.textureType = TextureImporterType.NormalMap;
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.mipmapEnabled = true;
                ti.anisoLevel = 4;
            }
        }
    }
}
