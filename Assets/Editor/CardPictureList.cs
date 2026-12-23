using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

// Writes down the names of the pictures on the runner cards before every build, so the game can load them in the
// background (CardWarmUp). The list is made again each time and is not in git.
public class CardPictureList : IPreprocessBuildWithReport
{
    const string File = "Assets/Resources/" + CardWarmUp.ListName + ".txt";
    static readonly string[] Folders = { "Emblem/Flaggor", "Emblem/Klubbar", "Basbilder", "Profilbilder" };
    static readonly HashSet<string> Pictures = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".gif", ".tga", ".psd", ".bmp", ".tif", ".tiff" };

    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report)
    {
        var names = new List<string>();
        foreach (string folder in Folders)
        {
            string full = "Assets/Resources/" + folder;
            if (!Directory.Exists(full)) continue;
            foreach (string file in Directory.GetFiles(full, "*", SearchOption.AllDirectories))
            {
                if (!Pictures.Contains(Path.GetExtension(file))) continue;
                string path = file.Replace('\\', '/').Substring("Assets/Resources/".Length);
                names.Add(path.Substring(0, path.Length - Path.GetExtension(path).Length));
            }
        }
        names.Sort(StringComparer.Ordinal);
        string text = string.Join("\n", names) + "\n";
        if (System.IO.File.Exists(File) && System.IO.File.ReadAllText(File) == text) return;
        System.IO.File.WriteAllText(File, text);
        AssetDatabase.ImportAsset(File, ImportAssetOptions.ForceSynchronousImport);
    }
}
