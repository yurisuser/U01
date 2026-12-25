using System;
using _Project.Scripts.Core;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.SystemMap;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace _Project.Scripts.Editor
{
    // Только для запуска из командной строки на изолированной копии.
    [InitializeOnLoad]
    public static class SceneTurnVerification
    {
        private static int _stage;
        private static double _start;
        private static int _expected;

        static SceneTurnVerification()
        {
            if (Application.isBatchMode && SessionState.GetBool(nameof(SceneTurnVerification), false))
                Register();
        }

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Запускайте проверку в пакетном режиме");
            SessionState.SetBool(nameof(SceneTurnVerification), true);
            EditorSceneManager.OpenScene("Assets/_Project/Scenes/Boot.unity");
            Register();
            EditorApplication.EnterPlaymode();
        }

        private static void Register()
        {
            _start = EditorApplication.timeSinceStartup;
            EditorApplication.update -= Poll;
            EditorApplication.update += Poll;
        }

        private static void Poll()
        {
            try
            {
                if (EditorApplication.timeSinceStartup - _start > 120)
                    throw new TimeoutException($"Переход между сценами, шаг {_stage}");
                if (!EditorApplication.isPlaying || !GameBootstrap.Instance) return;
                var state = GameBootstrap.GameState;
                string scene = SceneManager.GetActiveScene().name;
                switch (_stage)
                {
                    case 0 when scene == "GalaxyMap":
                        state.SetRequestedRunMode(ERunMode.Paused);
                        _stage++;
                        break;
                    case 1 when state.AtBoundary:
                        int system = Array.FindIndex(state.Galaxy, s => s.State.Ships.Count > 0);
                        if (!state.SelectSystemByIndex(system)) throw new InvalidOperationException("Нет системы");
                        SceneManager.LoadSceneAsync("SystemMap");
                        _stage++;
                        break;
                    case 2 when scene == "SystemMap" && state.AtBoundary:
                        _expected = state.CurrentTurnNumber + 1;
                        state.SetRequestedRunMode(ERunMode.Step);
                        _stage++;
                        break;
                    case 3 when state.CurrentTurnNumber == _expected && state.TurnProgress > 0 && state.TurnProgress < 1:
                        var map = UnityEngine.Object.FindFirstObjectByType<SystemMapRenderer>();
                        if (!map || state.GetActiveLocalSystem()?.State.CurrShipSnapshots.Count == 0)
                            throw new InvalidOperationException("Снимок кораблей не передан карте");
                        map.SendMessage("OnEscPressed", SendMessageOptions.RequireReceiver);
                        _stage++;
                        break;
                    case 4 when scene == "GalaxyMap":
                        if (state.CurrentTurnNumber != _expected || !state.AtBoundary || state.TurnProgress != 1)
                            throw new InvalidOperationException("Возврат с карты вне границы хода");
                        Debug.Log("SCENE_VERIFICATION_PASS");
                        Finish(0);
                        break;
                }
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Finish(1);
            }
        }

        private static void Finish(int result)
        {
            SessionState.EraseBool(nameof(SceneTurnVerification));
            EditorApplication.update -= Poll;
            EditorApplication.Exit(result);
        }
    }
}
