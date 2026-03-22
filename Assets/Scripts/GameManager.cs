using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.SceneManagement;

public class GameManager : MonoBehaviour
{  
    #region OnAwake
    public static GameManager Instance;
    void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
        }
    }
    #endregion


    #region OnStart
    public static string gameState = "init"; // init | MainMenu
    public static CharacterData famfare;
    void Start()
    {
        if(gameState == "init")
        {
            SceneManager.LoadScene("MainMenu",LoadSceneMode.Single);
            gameState = "MainMenu";
        }
    }
    #endregion
}
