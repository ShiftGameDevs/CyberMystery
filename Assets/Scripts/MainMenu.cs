using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Main menu with Start and Exit buttons.
/// Put this on the Canvas in your MainMenu scene and drag the two buttons into the slots.
/// </summary>
public class MainMenu : MonoBehaviour
{
    [Tooltip("Exact name of the scene to load when Start is pressed.")]
    [SerializeField] private string gameSceneName = "Game";

    [SerializeField] private Button startButton;
    [SerializeField] private Button exitButton;

    private void Awake()
    {
        if (startButton != null) startButton.onClick.AddListener(StartGame);
        if (exitButton != null) exitButton.onClick.AddListener(ExitGame);
    }

    private void Start()
    {
        // Coming back from the game: make sure the mouse is usable and time is running
        Time.timeScale = 1f;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    public void StartGame()
    {
        SceneManager.LoadScene(gameSceneName);
    }

    public void ExitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false; // Application.Quit does nothing in the editor
#else
        Application.Quit();
#endif
    }
}