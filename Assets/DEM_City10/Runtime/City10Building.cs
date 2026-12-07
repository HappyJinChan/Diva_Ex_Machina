// Diva Ex Machina - 10 m 積木城市：生成出來的一棟建築（工廠才有房間清單）。
// 在場景裡點建築會選到這個物件（SelectionBase），Inspector 有「設為可進入」和房間上鎖的開關（Editor/City10BuildingEditor.cs）。
// 這個元件只存生成時算好的房間清單；哪些建築可以進入、哪些房間上鎖，存在上層的 City10Region.enterable，重新生成也還在。
using System.Collections.Generic;
using UnityEngine;

namespace DivaExMachina.City10
{
    [SelectionBase, DisallowMultipleComponent]
    public class City10Building : MonoBehaviour
    {
        [Tooltip("建築 id：F<原點 x>_<原點 y>（公尺），跟 Python 的 DEM_Interior 一樣")]
        public string id;
        public string kind;
        [Tooltip("房間 id（建築 id/量體序號 + 字母）")]
        public List<string> rooms = new List<string>();
        [Tooltip("房間類型，跟 rooms 同順序")]
        public List<string> roomKinds = new List<string>();
        [Tooltip("夾層辦公室 id（房間 id.m<高度>o<序號>）")]
        public List<string> offices = new List<string>();
        [Tooltip("這次生成時有沒有畫內部")]
        public bool interiorBaked;

        public City10Region Region => GetComponentInParent<City10Region>();
    }
}
