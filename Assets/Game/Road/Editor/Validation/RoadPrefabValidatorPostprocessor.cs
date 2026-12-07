#if UNITY_EDITOR
using System.Linq;
using Game.Road.Runtime.Components;
using UnityEditor;
using UnityEngine;

namespace Game.Road.Editor.Validation
{
    /// <summary>
    /// Auto-runs validation of Road concerns on prefab import/save.
    /// Works only in the editor.
    /// </summary>
    public class RoadPrefabValidatorPostprocessor : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            foreach (var path in importedAssets)
            {
                if (!path.EndsWith(".prefab")) continue;

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;

                if (prefab.GetComponentsInChildren<RoadPathNode>(true).Length == 0) continue;

                RoadPrefabValidator.ValidatePrefab(prefab);
            }
        }
    }
}
#endif