#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class SoloPracticeCourtSetup
{
    [MenuItem("FourSquare/Add Solo Practice Court")]
    private static void AddCourt()
    {
        GameObject court = new GameObject("Solo Practice Court");
        Undo.RegisterCreatedObjectUndo(court, "Add Solo Practice Court");
        GameObject mainCourt = GameObject.Find("Game Court");
        court.transform.position = mainCourt != null
            ? mainCourt.transform.position + new Vector3(10f, 0f, 0f)
            : Vector3.zero;
        court.AddComponent<SoloPracticeCourt>();
        Selection.activeGameObject = court;
        EditorSceneManager.MarkSceneDirty(court.scene);
        Debug.Log("Solo practice court added. Move it to a clear, level area before playing.", court);
    }
}
#endif
