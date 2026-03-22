using UnityEngine;
using System.IO;

public class SaveManager : MonoBehaviour
{
    private string saveFilePath;
    void Start()
    {
        saveFilePath = Path.Combine(Application.persistentDataPath, "PlayerData.json");
        Debug.Log("Save file path: " + saveFilePath);
    }

    //Add a way to save as a specific name and a way to view and load specific files. 
    //Change the json file extension to .scrySav, then change it back when loading. 
    public void SaveGame()
    {
        SaveData data = new SaveData();
        data.famfareName = GameManager.famfare.characterName;
        data.famfareLevel = GameManager.famfare.level;
        string json = JsonUtility.ToJson(data,true);
        File.WriteAllText(saveFilePath, json);
    }
    public void LoadGame()
    {
        if (File.Exists(saveFilePath))
        {
            string json = File.ReadAllText(saveFilePath);
            SaveData data = JsonUtility.FromJson<SaveData>(json);
            GameManager.famfare.characterName = data.famfareName;
            GameManager.famfare.level = data.famfareLevel;
        }
    }
}
