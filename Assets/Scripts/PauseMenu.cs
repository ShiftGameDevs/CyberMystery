using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// In-game pause menu. Press Esc (or Start on a gamepad) to pause / resume.
///
/// While paused: the game freezes, the camera stops turning and the mouse is free to click.
/// Resuming puts everything back the way it was (so pausing during a conversation still
/// leaves the mouse free for the dialogue afterwards).
///
/// Put this on the Canvas in your game scene, then drag in the pause panel and its buttons.
/// </summary>
public class PauseMenu : MonoBehaviour
{
    [SerializeField] private GameObject pausePanel;
    [SerializeField] private Button resumeButton;
    [SerializeField] private Button exitButton;

    [Tooltip("Scene Exit goes to. Leave empty to quit the game instead.")]
    [SerializeField] private string mainMenuSceneName = "MainMenu";

    [Tooltip("Camera script to freeze while paused. Empty = finds ThirdPersonCamera on the main camera.")]
    [SerializeField] private MonoBehaviour cameraScript;

    public static bool IsPaused { get; private set; }

    // What things were like before pausing, so Resume can put them back
    private bool cameraWasEnabled;
    private CursorLockMode previousLock;
    private bool previousCursorVisible;

    private void Awake()
    {
        if (cameraScript == null && Camera.main != null)
            cameraScript = Camera.main.GetComponent("ThirdPersonCamera") as MonoBehaviour;
        if (resumeButton != null) resumeButton.onClick.AddListener(Resume);
        if (exitButton != null) exitButton.onClick.AddListener(Exit);

        if (pausePanel != null) pausePanel.SetActive(false);
        IsPaused = false;
        Time.timeScale = 1f;
    }

    private void Update()
    {
        bool pressed = (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) ||
                       (Gamepad.current != null && Gamepad.current.startButton.wasPressedThisFrame);
        if (!pressed) return;

        if (IsPaused) Resume();
        else Pause();
    }

    public void Pause()
    {
        if (IsPaused) return;
        IsPaused = true;

        previousLock = Cursor.lockState;
        previousCursorVisible = Cursor.visible;
        cameraWasEnabled = cameraScript != null && cameraScript.enabled;

        Time.timeScale = 0f;                     // freezes movement, animation and physics
        AudioListener.pause = true;
        if (cameraScript != null) cameraScript.enabled = false;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        if (pausePanel != null) pausePanel.SetActive(true);
    }

    public void Resume()
    {
        if (!IsPaused) return;
        IsPaused = false;

        if (pausePanel != null) pausePanel.SetActive(false);

        Time.timeScale = 1f;
        AudioListener.pause = false;

        // Wait one frame before handing control back, so the Esc press that resumed the game
        // isn't also read by the camera (which uses Esc to free the mouse)
        StartCoroutine(RestoreNextFrame());
    }

    private IEnumerator RestoreNextFrame()
    {
        yield return null;
        if (IsPaused) yield break; // paused again in the meantime
        if (cameraScript != null) cameraScript.enabled = cameraWasEnabled;
        Cursor.lockState = previousLock;
        Cursor.visible = previousCursorVisible;
    }

    public void Exit()
    {
        Time.timeScale = 1f;
        AudioListener.pause = false;
        IsPaused = false;

        if (!string.IsNullOrEmpty(mainMenuSceneName))
        {
            SceneManager.LoadScene(mainMenuSceneName);
            return;
        }

#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void OnDestroy()
    {
        // Never leave the game frozen if this scene unloads while paused
        if (IsPaused) { Time.timeScale = 1f; AudioListener.pause = false; IsPaused = false; }
    }
}