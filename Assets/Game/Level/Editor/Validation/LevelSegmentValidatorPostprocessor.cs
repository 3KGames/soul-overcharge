#if UNITY_EDITOR
using Game.Level.Runtime.Segments;
using UnityEditor;
using UnityEngine;

namespace Game.Level.Editor.Validation
{
    /// <summary>
    /// Авто-запуск валидации Level-концернов при импорте/сохранении префаба.
    /// Работает только в редакторе.
    /// </summary>
    public class LevelSegmentValidatorPostprocessor : AssetPostprocessor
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

                if (prefab.GetComponentsInChildren<MapRegion>(true).Length == 0) continue;

                LevelSegmentValidator.ValidatePrefab(prefab);
            }
        }
    }
}
#endif