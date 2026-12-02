#nullable enable
using System;
using System.Linq;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Yarn.Unity;

public class CyberpunkDialoguePresenter : DialoguePresenterBase
{
    [Header("References")]
    [SerializeField] private DialogueRunner? dialogueRunner;

    [Header("UI Containers")]
    [SerializeField] private GameObject? dialogueRoot;
    [SerializeField] private TextMeshProUGUI? speakerText;
    [SerializeField] private TextMeshProUGUI subtitleText = null!;

    [Header("Typewriter")]
    [SerializeField] private float charsPerSecond = 45f;

    [Header("Options")]
    [SerializeField] private Transform optionsContainer = null!;
    [SerializeField] private Button optionButtonPrefab = null!;
    [SerializeField] private Color yellowChoiceColor = new Color(1f, 0.85f, 0.2f);
    [SerializeField] private Color blueChoiceColor = new Color(0.3f, 0.75f, 1f);

    private bool isLineRunning;
    private bool isTyping;

    private void Awake()
    {
        if (dialogueRunner == null)
            dialogueRunner = GetComponentInParent<DialogueRunner>();
    }

    private void Update()
    {
        if (!isLineRunning || dialogueRunner == null)
            return;

        if (WasAdvancePressedThisFrame())
        {
            if (isTyping)
                dialogueRunner.RequestHurryUpLine();
            else
                dialogueRunner.RequestNextLine();
        }
    }

    private bool WasAdvancePressedThisFrame()
    {
#if ENABLE_INPUT_SYSTEM
        bool mouseClicked = UnityEngine.InputSystem.Mouse.current != null
            && UnityEngine.InputSystem.Mouse.current.leftButton.wasPressedThisFrame;

        var kb = UnityEngine.InputSystem.Keyboard.current;
        bool keyPressed = kb != null && (
            kb.spaceKey.wasPressedThisFrame ||
            kb.enterKey.wasPressedThisFrame ||
            kb.numpadEnterKey.wasPressedThisFrame);

        return mouseClicked || keyPressed;
#elif ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetMouseButtonDown(0)
            || Input.GetKeyDown(KeyCode.Space)
            || Input.GetKeyDown(KeyCode.Return);
#else
        return false;
#endif
    }

    // Yarn Spinner 3.3+ calls the CancellationToken versions of these two methods;
    // the old no-argument versions are never called, so the UI was never cleared or hidden.
    public override YarnTask OnDialogueStartedAsync(CancellationToken token)
    {
        if (dialogueRoot != null)
            dialogueRoot.SetActive(true);

        ClearText();
        return YarnTask.CompletedTask;
    }

    public override YarnTask OnDialogueCompleteAsync(CancellationToken token)
    {
        ClearText();

        if (dialogueRoot != null)
            dialogueRoot.SetActive(false);

        return YarnTask.CompletedTask;
    }

    public override async YarnTask RunLineAsync(LocalizedLine line, LineCancellationToken token)
    {
        if (dialogueRoot != null)
            dialogueRoot.SetActive(true);

        isLineRunning = true;
        isTyping = true;

        try
        {
            string bodyText;
            if (speakerText != null)
            {
                speakerText.text = line.CharacterName ?? string.Empty;
                bodyText = line.TextWithoutCharacterName.Text;
            }
            else
            {
                bodyText = line.Text.Text;
            }

            subtitleText.text = bodyText;
            subtitleText.maxVisibleCharacters = 0;

            float visibleChars = 0f;
            while (subtitleText.maxVisibleCharacters < bodyText.Length)
            {
                if (token.NextContentToken.IsCancellationRequested)
                    return;

                if (token.HurryUpToken.IsCancellationRequested)
                {
                    subtitleText.maxVisibleCharacters = bodyText.Length;
                    break;
                }

                visibleChars += Time.deltaTime * charsPerSecond;
                subtitleText.maxVisibleCharacters = Mathf.FloorToInt(visibleChars);
                await YarnTask.Yield();
            }

            isTyping = false;

            // Automatically open choices on #lastline without requiring an extra click
            bool isFollowedByOptions = line.Metadata != null && line.Metadata.Contains("lastline");
            if (isFollowedByOptions)
                return;

            while (!token.NextContentToken.IsCancellationRequested)
            {
                await YarnTask.Yield();
            }
        }
        finally
        {
            isTyping = false;
            isLineRunning = false;
        }
    }

    public override async YarnTask<DialogueOption?> RunOptionsAsync(
        DialogueOption[] dialogueOptions, LineCancellationToken cancellationToken)
    {
        DialogueOption? selectedOption = null;

        foreach (var option in dialogueOptions)
        {
            if (!option.IsAvailable)
                continue;

            Button btn = Instantiate(optionButtonPrefab, optionsContainer);
            var label = btn.GetComponentInChildren<TextMeshProUGUI>();

            string[] tags = option.Line.Metadata ?? Array.Empty<string>();
            bool isBlue = tags.Contains("blue");
            bool isStand = tags.Contains("action:stand");

            string prefix = isStand ? "[Stand] " : "";
            if (label != null)
            {
                label.text = prefix + option.Line.TextWithoutCharacterName.Text;
                label.color = isBlue ? blueChoiceColor : yellowChoiceColor;
            }

            DialogueOption capturedOption = option;
            btn.onClick.AddListener(() => selectedOption = capturedOption);
        }

        while (selectedOption == null && !cancellationToken.NextContentToken.IsCancellationRequested)
        {
            await YarnTask.Yield();
        }

        foreach (Transform child in optionsContainer)
        {
            Destroy(child.gameObject);
        }
        ClearText();

        return selectedOption;
    }

    private void ClearText()
    {
        if (speakerText != null) speakerText.text = string.Empty;
        if (subtitleText != null) subtitleText.text = string.Empty;
    }
}