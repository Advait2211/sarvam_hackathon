using System.IO;
using UnityEditor.Android;

namespace Kasrat.EditorTools
{
    /// <summary>
    /// Takes the internet permission out of the Android app, so the phone itself guarantees that no camera picture can leave it.
    /// When the live Sarvam voice needs the network, delete this file.
    /// </summary>
    public sealed class AndroidPrivacy : IPostGenerateGradleAndroidProject
    {
        public int callbackOrder => 100;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            // Both the library and the launcher: the launcher's manifest has the final say.
            foreach (var m in new[] { Path.Combine(path, "src", "main", "AndroidManifest.xml"), Path.Combine(path, "..", "launcher", "src", "main", "AndroidManifest.xml") })
            {
                if (!File.Exists(m)) continue;
                var xml = File.ReadAllText(m);
                const string tools = "xmlns:tools=\"http://schemas.android.com/tools\"", name = "android:name=\"android.permission.INTERNET\"";
                if (!xml.Contains(tools)) xml = xml.Replace("<manifest ", "<manifest " + tools + " ");
                xml = xml.Replace("<uses-permission " + name + " />", "").Replace("<uses-permission " + name + "/>", "");
                xml = xml.Replace("</manifest>", "  <uses-permission " + name + " tools:node=\"remove\" />\n</manifest>");
                File.WriteAllText(m, xml);
            }
        }
    }
}
