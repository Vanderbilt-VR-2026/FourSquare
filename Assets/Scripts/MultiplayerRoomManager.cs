using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Fusion;
using Fusion.Photon.Realtime;
using Fusion.Sockets;
using Photon.Voice.Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
#endif

public class MultiplayerRoomManager : MonoBehaviour, INetworkRunnerCallbacks
{
    [Header("Lobby Session")]
    [SerializeField, Range(1, 4)] private int maximumPlayers = 4;
    [SerializeField, Range(1, 4)] private int requiredPlayersCount = 2;

    [Header("Scene Transition")]
    [SerializeField] private string cityScenePath = "Assets/Scenes/City.unity";
    [SerializeField] private string endScenePath = "Assets/Scenes/EndScene.unity";
#if UNITY_EDITOR
    [Header("Editor Testing")]
    [Tooltip("Run this Editor client as desktop without taking over an active headset.")]
    [SerializeField] private bool disableXRInEditor;
#endif

    private NetworkRunner runner;
    private bool isLoadingCity;
    private bool isLoadingEndScene;
    private bool isStartingRoom;
    private bool soloQuickStart;

    public static MultiplayerRoomManager Instance { get; private set; }
    public NetworkRunner Runner => runner;
    public int MaximumPlayers => Mathf.Clamp(maximumPlayers, 1, 4);
    public int RequiredPlayersCount => soloQuickStart
        ? 1
        : Mathf.Clamp(requiredPlayersCount, 1, MaximumPlayers);
    public bool IsSoloQuickStart => soloQuickStart;
    public string CurrentRoomCode { get; private set; }
    public bool IsConnected => runner != null && runner.IsRunning;
    public int PlayerCount => IsConnected ? runner.ActivePlayers.Count() : 0;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogError("A second MultiplayerRoomManager was found; destroying the duplicate.", this);
            Destroy(gameObject);
            return;
        }

        Instance = this;
#if UNITY_EDITOR
        DisableSimulatorForActiveOpenXRHeadset();
#endif
    }

#if UNITY_EDITOR
    private void DisableSimulatorForActiveOpenXRHeadset()
    {
        UnityEngine.XR.Management.XRManagerSettings manager =
            UnityEngine.XR.Management.XRGeneralSettings.Instance?.Manager;
        if (!UnityEngine.XR.XRSettings.isDeviceActive ||
            manager?.activeLoader == null ||
            !manager.activeLoader.GetType().Name.Contains("OpenXR"))
        {
            return;
        }

        bool disabledSimulator = false;
        XRInteractionSimulator interactionSimulator =
            FindAnyObjectByType<XRInteractionSimulator>();
        if (interactionSimulator != null && interactionSimulator.enabled)
        {
            interactionSimulator.enabled = false;
            disabledSimulator = true;
        }

        XRDeviceSimulator deviceSimulator =
            FindAnyObjectByType<XRDeviceSimulator>();
        if (deviceSimulator != null && deviceSimulator.enabled)
        {
            deviceSimulator.enabled = false;
            disabledSimulator = true;
        }

        if (disabledSimulator)
        {
            Debug.LogWarning(
                "Disabled the XR simulator because a real OpenXR headset is active. " +
                "Use the simulator only for desktop Editor testing without a headset.",
                this);
        }
    }
#endif

    public Task<bool> CreateRoom(string roomCode)
    {
        return StartRoom(roomCode, createRoom: true, quickStartSolo: false);
    }

    public Task<bool> CreateQuickStartRoom(string roomCode)
    {
        return StartRoom(roomCode, createRoom: true, quickStartSolo: true);
    }

    public Task<bool> JoinRoom(string roomCode)
    {
        return StartRoom(roomCode, createRoom: false, quickStartSolo: false);
    }

    private async Task<bool> StartRoom(string roomCode, bool createRoom, bool quickStartSolo)
    {
        if (isStartingRoom)
        {
            Debug.LogWarning("A room connection is already in progress.", this);
            return false;
        }

        isStartingRoom = true;

        if (runner != null)
        {
            if (!runner.IsRunning)
            {
                await CleanupStaleRunner();
            }
            else
            {
                Debug.LogWarning("Already connected to a room.", this);
                isStartingRoom = false;
                return false;
            }
        }

        await CleanupOldFusionState();

        if (runner != null)
        {
            Debug.LogWarning("Already connected to a room.", this);
            isStartingRoom = false;
            return false;
        }

        if (string.IsNullOrWhiteSpace(roomCode))
        {
            Debug.LogError("Fusion room code cannot be empty.", this);
            isStartingRoom = false;
            return false;
        }

        roomCode = roomCode.Trim().ToUpperInvariant();
        soloQuickStart = quickStartSolo;
        GameObject runnerObject = new GameObject("FourSquare NetworkRunner");
        NetworkRunner startingRunner = null;
        isStartingRoom = true;

        try
        {
#if UNITY_EDITOR
            DisableEditorXRIfRequested();
#endif
            runner = runnerObject.AddComponent<NetworkRunner>();
            startingRunner = runner;
            startingRunner.ProvideInput = true;
            startingRunner.AddCallbacks(this);
            FusionVoiceClient voiceClient = runnerObject.AddComponent<FusionVoiceClient>();
            voiceClient.UseFusionAppSettings = true;
            startingRunner.RemoveCallbacks(voiceClient);
            startingRunner.AddCallbacks(voiceClient);
            // Existing Fusion scene and object management
            INetworkSceneManager sceneManager =
                runnerObject.AddComponent<NetworkSceneManagerDefault>();
            INetworkObjectProvider objectProvider =
                runnerObject.AddComponent<NetworkObjectProviderDefault>();

            Scene activeScene = SceneManager.GetActiveScene();
            NetworkSceneInfo initialScene = new NetworkSceneInfo();
            if (activeScene.buildIndex >= 0)
            {
                initialScene.AddSceneRef(
                    SceneRef.FromIndex(activeScene.buildIndex),
                    LoadSceneMode.Single);
            }

            if (!PhotonAppSettings.TryGetGlobal(out PhotonAppSettings photonAppSettings) ||
                photonAppSettings == null ||
                photonAppSettings.AppSettings == null)
            {
                Debug.LogError(
                    "Fusion PhotonAppSettings could not be loaded. Configure a Fusion App ID in Photon/Fusion/Resources/PhotonAppSettings.asset.",
                    this);
                await CleanupFailedConnection(runnerObject, startingRunner);
                return false;
            }

            StartGameResult result = await startingRunner.StartGame(new StartGameArgs
            {
                GameMode = GameMode.Shared,
                SessionName = roomCode,
                PlayerCount = MaximumPlayers,
                EnableClientSessionCreation = createRoom,
                Scene = initialScene,
                SceneManager = sceneManager,
                ObjectProvider = objectProvider,
                CustomPhotonAppSettings = photonAppSettings.AppSettings
            });

            if (!result.Ok)
            {
                Debug.LogError(
                    $"Could not {(createRoom ? "create" : "join")} Fusion Shared Mode session " +
                    $"'{roomCode}': {result.ShutdownReason}\n" +
                    $"ErrorMessage: {result.ErrorMessage}\n" +
                    $"StackTrace: {result.StackTrace}",
                    this);
                await CleanupFailedConnection(runnerObject, startingRunner);
                return false;
            }

            if (runner != startingRunner && startingRunner.IsRunning)
                runner = startingRunner;

            CurrentRoomCode = roomCode;
            isLoadingCity = false;
            isLoadingEndScene = false;
            isStartingRoom = false;
            if (transform.parent != null)
                transform.SetParent(null, true);
            DontDestroyOnLoad(gameObject);
            DontDestroyOnLoad(runnerObject);
#if UNITY_EDITOR
            KeepDeviceSimulatorAcrossSceneLoads();
#endif

            Debug.Log(
                $"Connected to Fusion Shared Mode session '{roomCode}' as " +
                $"{(startingRunner.IsSharedModeMasterClient ? "Master Client" : "Client")}.",
                this);

            TryStartCityTransition();
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
            await CleanupFailedConnection(runnerObject, startingRunner);
            return false;
        }
    }

#if UNITY_EDITOR
    private void KeepDeviceSimulatorAcrossSceneLoads()
    {
        XRInteractionSimulator interactionSimulator =
            FindAnyObjectByType<XRInteractionSimulator>();
        if (interactionSimulator != null && interactionSimulator.isActiveAndEnabled)
        {
            DontDestroyOnLoad(interactionSimulator.transform.root.gameObject);
            return;
        }

        XRDeviceSimulator simulator =
            FindAnyObjectByType<XRDeviceSimulator>();
        if (simulator == null || !simulator.isActiveAndEnabled)
        {
            Debug.LogWarning(
                "No active XR Device Simulator was found in the Editor. Add its prefab to the Start Scene " +
                "and assign the simulator and controller action assets before testing simulated hands.",
                this);
            return;
        }

        DontDestroyOnLoad(simulator.transform.root.gameObject);
    }
#endif

#if UNITY_EDITOR
    private void DisableEditorXRIfRequested()
    {
        if (!disableXRInEditor)
            return;

        UnityEngine.XR.Management.XRManagerSettings manager =
            UnityEngine.XR.Management.XRGeneralSettings.Instance?.Manager;
        if (manager == null || manager.activeLoader == null)
            return;

        manager.StopSubsystems();
        manager.DeinitializeLoader();
        Debug.Log(
            "Stopped the Unity Editor XR loader for desktop multiplayer testing. " +
            "Quest builds are unaffected.",
            this);
    }
#endif

    private async Task CleanupFailedConnection(
        GameObject runnerObject,
        NetworkRunner failedRunnerOverride = null)
    {
        NetworkRunner failedRunner = failedRunnerOverride != null
            ? failedRunnerOverride
            : runner;
        if (runner == failedRunner)
            runner = null;
        CurrentRoomCode = null;
        soloQuickStart = false;

        if (failedRunner != null && failedRunner.IsRunning)
        {
            try
            {
                await failedRunner.Shutdown();
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Runner cleanup failed: {exception.Message}", this);
            }
        }

        if (runnerObject != null)
            Destroy(runnerObject);
        isStartingRoom = false;
    }

    private void TryStartCityTransition()
    {
        if (!IsConnected ||
            !runner.IsSharedModeMasterClient ||
            isStartingRoom ||
            isLoadingCity ||
            isLoadingEndScene ||
            PlayerCount < RequiredPlayersCount)
        {
            return;
        }

        int cityBuildIndex = SceneUtility.GetBuildIndexByScenePath(cityScenePath);
        if (cityBuildIndex < 0)
        {
            Debug.LogError(
                $"City scene '{cityScenePath}' is not enabled in Build Settings.",
                this);
            return;
        }

        Scene activeScene = SceneManager.GetActiveScene();
        if (activeScene.buildIndex == cityBuildIndex)
            return;

        isLoadingCity = true;
        Debug.Log(
            $"Lobby threshold reached ({PlayerCount}/{RequiredPlayersCount}); " +
            $"loading City for the Fusion session.",
            this);
        runner.LoadScene(
            SceneRef.FromIndex(cityBuildIndex),
            new LoadSceneParameters(LoadSceneMode.Single),
            setActiveOnLoad: true);
    }

    public async Task LeaveRoom()
    {
        NetworkRunner runnerToShutdown = runner;
        if (runnerToShutdown == null)
        {
            isStartingRoom = false;
            isLoadingCity = false;
            isLoadingEndScene = false;
            CurrentRoomCode = null;
            soloQuickStart = false;
            return;
        }

        runner = null;
        CurrentRoomCode = null;
        soloQuickStart = false;
        isLoadingCity = false;
        isLoadingEndScene = false;
        isStartingRoom = false;

        try
        {
            if (runnerToShutdown.IsRunning)
                await runnerToShutdown.Shutdown();
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"Runner shutdown failed: {exception.Message}", this);
        }
        finally
        {
            if (runnerToShutdown != null)
                Destroy(runnerToShutdown.gameObject);

        }

        Debug.Log("Left Fusion session.");
    }

    private async Task CleanupStaleRunner()
    {
        NetworkRunner staleRunner = runner;
        runner = null;
        CurrentRoomCode = null;
        isLoadingCity = false;
        isLoadingEndScene = false;

        if (staleRunner == null)
            return;

        staleRunner.RemoveCallbacks(this);
        if (staleRunner.IsRunning)
        {
            try
            {
                await staleRunner.Shutdown();
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Stale runner shutdown failed: {exception.Message}", this);
            }
        }

        if (staleRunner != null)
            Destroy(staleRunner.gameObject);
    }

    private async Task CleanupOldFusionState()
    {
        FourSquareFusionSession fusionSession = FourSquareFusionSession.Instance;
        if (fusionSession != null)
        {
            await fusionSession.DisconnectAsync();
        }

        if (runner != null)
        {
            await LeaveRoom();
        }

        NetworkRunner[] existingRunners =
            FindObjectsByType<NetworkRunner>(FindObjectsSortMode.None);
        foreach (NetworkRunner existingRunner in existingRunners)
        {
            if (existingRunner == null)
                continue;

            existingRunner.RemoveCallbacks(this);
            if (existingRunner.IsRunning)
            {
                try
                {
                    await existingRunner.Shutdown();
                }
                catch (Exception exception)
                {
                    Debug.LogWarning(
                        $"Could not shut down stale Fusion runner: {exception.Message}",
                        this);
                }
            }

            if (existingRunner != null)
                Destroy(existingRunner.gameObject);
        }

        runner = null;
        CurrentRoomCode = null;
        isLoadingCity = false;
        isLoadingEndScene = false;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        if (runner != null)
        {
            runner.RemoveCallbacks(this);
            if (runner.IsRunning)
                _ = runner.Shutdown();
        }
    }

    public void OnPlayerJoined(NetworkRunner callbackRunner, PlayerRef player)
    {
        if (callbackRunner != runner)
            return;

        Debug.Log($"Fusion player {player} joined; session count is {PlayerCount}.", this);
        TryStartCityTransition();
    }

    public void OnPlayerLeft(NetworkRunner callbackRunner, PlayerRef player)
    {
        if (callbackRunner != runner || isLoadingEndScene)
            return;

        int cityBuildIndex = SceneUtility.GetBuildIndexByScenePath(cityScenePath);
        if (SceneManager.GetActiveScene().buildIndex != cityBuildIndex)
            return;

        isLoadingEndScene = true;
        if (!callbackRunner.IsSharedModeMasterClient)
            return;

        int endBuildIndex = SceneUtility.GetBuildIndexByScenePath(endScenePath);
        if (endBuildIndex < 0)
        {
            Debug.LogError(
                $"End scene '{endScenePath}' is not enabled in Build Settings.",
                this);
            return;
        }

        Debug.LogWarning(
            $"Fusion player {player} left the City scene; loading the End scene for the session.",
            this);
        callbackRunner.LoadScene(
            SceneRef.FromIndex(endBuildIndex),
            new LoadSceneParameters(LoadSceneMode.Single),
            setActiveOnLoad: true);
    }

    public void OnShutdown(NetworkRunner callbackRunner, ShutdownReason shutdownReason)
    {
        if (callbackRunner != runner)
            return;

        runner = null;
        CurrentRoomCode = null;
        soloQuickStart = false;
        isLoadingCity = false;
        isLoadingEndScene = false;
        isStartingRoom = false;
        FourSquareFusionSession.Instance?.OnSessionShutdown();
        Debug.LogWarning($"Fusion session shut down: {shutdownReason}.", this);
    }

    public void OnSceneLoadDone(NetworkRunner callbackRunner)
    {
        if (callbackRunner != runner)
            return;

        FourSquareFusionSession sceneSession =
            FindAnyObjectByType<FourSquareFusionSession>();
        if (sceneSession != null)
            sceneSession.AdoptRunner(callbackRunner);
    }

    public void OnObjectExitAOI(NetworkRunner callbackRunner, NetworkObject obj, PlayerRef player) { }
    public void OnObjectEnterAOI(NetworkRunner callbackRunner, NetworkObject obj, PlayerRef player) { }
    public void OnInput(NetworkRunner callbackRunner, NetworkInput input) { }
    public void OnInputMissing(NetworkRunner callbackRunner, PlayerRef player, NetworkInput input) { }
    void INetworkRunnerCallbacks.OnConnectedToServer(NetworkRunner callbackRunner) { }
    void INetworkRunnerCallbacks.OnDisconnectedFromServer(
        NetworkRunner callbackRunner,
        NetDisconnectReason reason) { }
    public void OnConnectRequest(NetworkRunner callbackRunner, NetworkRunnerCallbackArgs.ConnectRequest request, byte[] token) { }
    public void OnConnectFailed(NetworkRunner callbackRunner, NetAddress remoteAddress, NetConnectFailedReason reason) { }
    public void OnSessionListUpdated(NetworkRunner callbackRunner, List<SessionInfo> sessionList) { }
    public void OnCustomAuthenticationResponse(NetworkRunner callbackRunner, Dictionary<string, object> data) { }
    public void OnHostMigration(NetworkRunner callbackRunner, HostMigrationToken hostMigrationToken) { }
    public void OnReliableDataReceived(NetworkRunner callbackRunner, PlayerRef player, ReliableKey key, ReadOnlySpan<byte> data) { }
    public void OnReliableDataProgress(NetworkRunner callbackRunner, PlayerRef player, ReliableKey key, float progress) { }
    public void OnSceneLoadStart(NetworkRunner callbackRunner) { }
}
