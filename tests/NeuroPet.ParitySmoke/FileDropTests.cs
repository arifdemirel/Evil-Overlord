using System.IO;
using NeuroPet.App;

static partial class Program
{
    static void CheckDropReceipt()
    {
        var chime = ReferenceChime.CreateWave();
        Check(chime.Length == 50758 && System.Text.Encoding.ASCII.GetString(chime, 0, 4) == "RIFF" &&
            System.Text.Encoding.ASCII.GetString(chime, 8, 4) == "WAVE" &&
            BitConverter.ToInt32(chime, 24) == 22050 && chime.Skip(44).Any(b => b != 0),
            "reference reminder and hide-and-seek chime is an audible 1.15 second PCM wave");
        var cork = ReferenceCork.CreateWave();
        Check(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(cork)) ==
            "37EF6CE54C81874659C730FC27240A0BB0D4D2080DE46899357DF4C6E7CC9D68",
            "banana rum cork sound matches the reference Java PCM wave");
        WaveVolume.Scale(cork, 0);
        Check(cork.Skip(44).All(b => b == 0), "cork sound respects dialogue volume");
        Check(CookieWindow.DiscardOpacity(901) == 1 && CookieWindow.DiscardOpacity(900) == 1 &&
            CookieWindow.DiscardOpacity(450) == .5 && CookieWindow.DiscardOpacity(0) == 0,
            "discarded corks and bottles fade over the original 900 milliseconds");
        var root = Directory.CreateTempSubdirectory("pet-drop-");
        var folder = root.CreateSubdirectory("my folder.png");
        try
        {
            string path = folder.FullName;
            Check(DropReceipt.IsLocalDirectory(path) &&
                DropReceipt.Classify([path], true) == new DropReceipt("drop.folder", ""),
                "local folder metadata takes precedence over a file extension");
            Check(DropReceipt.Classify([path + "\\"]).Topic == "drop.folder" &&
                DropReceipt.Classify([path, "b", "c", "d"], true) == new DropReceipt("drop.many", "x4"),
                "trailing slash and four-item stack take the expected priority");
        }
        finally { folder.Delete(); root.Delete(); }
        Check(!DropReceipt.IsLocalDirectory(@"\\invalid\share\item") && !DropReceipt.IsLocalDirectory("item"),
            "UNC and relative drops skip folder probes");
        var picture = DropReceipt.Classify(["a.PnG"]);
        var code = DropReceipt.Classify(["test.ts"]);
        Check(picture == new DropReceipt("drop.picture", "PNG") && code.Topic == "drop.code" &&
            picture.BandColor != code.BandColor && DropReceipt.Classify(["long.abcdef"]).Label == "",
            "drop badges abbreviate file types and use category colors");
        Check(DropReceipt.Motion(0) == (46, 0) && DropReceipt.Motion(380) == (0, 1) &&
            DropReceipt.Motion(3100).Opacity is > 0 and < 1 && DropReceipt.Motion(3400) == (70, 0),
            "drop icon enters, floats and fades out");
        Check(DropReceipt.Position(-45, -1920, 0, 1, false) == -113 &&
            DropReceipt.Position(-1460, -1920, 0, 2, true) == -1336 &&
            DropReceipt.Position(860, 0, 1000, 2, false) == 724,
            "drop icon uses available monitor space, pet scale and turtle spacing");
    }

}
