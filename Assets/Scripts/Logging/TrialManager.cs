using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class TrialManager : MonoBehaviour
{
    
    [Header("References")]
    public CsvLogger logger;         
    public Text legacyText;           
    public TMP_Text tmpText;          

  
    [Header("Gestures & Repetitions")]
    public string[] gestures = { "Open", "Grab", "OnePointForward", "ThumbsUp", "ThumbsDown", "Backhand" };
    public int repsPerGesture = 3;         
    public float nextTrialDelay = 0.7f;    

    [Header("Decision")]
    public float acceptThreshold = 0.70f;  
    public int acceptFrames = 3;           

    [Header("Gating (require neutral before each trial)")]
    public string neutralLabel = "Normal";  
    public int neutralFrames = 6;          

    
    int trialCount = 0;
    int totalTrials = 0;
    string currentTarget = "-";
    string trialId = "-";
    bool trialActive = false;
    bool waitingForNeutral = true;
    int neutralCount = 0;
    int acceptStreak = 0;

    void Awake()
    {
        if (!logger) logger = FindObjectOfType<CsvLogger>();


        if (!legacyText && !tmpText)
        {
            var go = GameObject.Find("PromptText");
            if (go)
            {
                tmpText = go.GetComponent<TMP_Text>();
                if (!tmpText) legacyText = go.GetComponent<Text>();
            }
        }

        Debug.Log($"[TrialManager] logger={(logger ? logger.name : "null")}, legacyText={(legacyText ? legacyText.name : "null")}, tmpText={(tmpText ? tmpText.name : "null")}");
    }

    void Start()
    {
        if (!HasText())
        {
            Debug.LogError("[TrialManager] No UI text found. Create a Canvas → UI → Text (or TextMeshPro) named 'PromptText' and assign it.");
            return;
        }
        totalTrials = gestures.Length * repsPerGesture;
        NextTrial();
    }

    bool HasText() => (tmpText != null) || (legacyText != null);

    void SetPrompt(string txt)
    {
        if (tmpText) tmpText.text = txt;
        else if (legacyText) legacyText.text = txt;
    }

    void NextTrial()
    {
        if (trialCount >= totalTrials)
        {
            SetPrompt("Done ✅");
            return;
        }

        currentTarget = gestures[Random.Range(0, gestures.Length)];
        trialId = System.Guid.NewGuid().ToString("N");
        trialCount++;

        // Gate: require neutral before accepting
        waitingForNeutral = true;
        neutralCount = 0;
        trialActive = false;
        acceptStreak = 0;

        logger?.Log(trialId, currentTarget, "-", -1f, -1, "trial_start");
        SetPrompt($"Relax to neutral…    ({trialCount}/{totalTrials})");
        Debug.Log($"[TrialManager] Trial {trialCount}/{totalTrials}: target={currentTarget}");
    }

    // Called for every packet from Python (via PredictionBridge)
    public void OnPrediction(string label, float conf, long modelTs)
    {
        // --- NEUTRAL GATE ---
        if (waitingForNeutral)
        {
            bool isNeutral = (label == neutralLabel) || (label == "None");
            if (isNeutral)
            {
                neutralCount++;
                if (neutralCount >= neutralFrames)
                {
                    waitingForNeutral = false;
                    trialActive = true;
                    acceptStreak = 0;
                    SetPrompt($"Do: {currentTarget}    ({trialCount}/{totalTrials})");
                }
            }
            else
            {
                neutralCount = 0;
            }
            return;                 // <-- important: no logging during neutral gate
        }

        if (!trialActive) return;

        // --- DEBOUNCED ACCEPT ---
        if (label == currentTarget && conf >= acceptThreshold)
        {
            acceptStreak++;
            if (acceptStreak >= acceptFrames)
            {
                logger?.Log(trialId, currentTarget, label, conf, modelTs, "action");
                trialActive = false;
                acceptStreak = 0;
                Invoke(nameof(NextTrial), nextTrialDelay);
            }
        }
        else
        {
            acceptStreak = 0;
            if (label == currentTarget || conf >= 0.40f)   // keep only useful rows
                logger?.Log(trialId, currentTarget, label, conf, modelTs, "pred");
        }
    }

}
