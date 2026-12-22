using AwAUI;
using AwAUI.Graphics;
using AwAUI.Headless;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Tests of the capture screen.</summary>
public static partial class UiTests
{
    static async Task CaptureScenarios()
    {
        await TestAsync("ui capture: covered places stay covered for text recognition, formulas and translation", async () =>
        {
            foreach (var (button, action) in new[] { ("Recognize text", CaptureAction.Ocr), ("Formula to LaTeX", CaptureAction.Latex), ("Translate", CaptureAction.Translate) })
            {
                App.Config.CornerRadiusRatio = 0.5f;
                var r = await After(async w => { await Push(w, "Mosaic"); await Drag(w, new Point(205, 160), new Point(480, 340)); await Push(w, button); });
                App.Config.CornerRadiusRatio = 0;
                Equal(action, r!.Action);
                var (sent, plain) = (r.RenderPlain(), r.Shot.Crop(r.Region));
                Equal(new PixelSize(300, 200), new PixelSize(sent.Width, sent.Height), "the picture has the size of the region, without decoration");
                Equal(plain.Sample(0, 0), sent.Sample(0, 0), "rounded corners are left out");
                static int Dark(Bitmap b) => Enumerable.Range(10, 260).Sum(x => Enumerable.Range(15, 160).Count(y => b.Sample(x, y).Luma < 90));
                True(Dark(plain) > 200, $"the test text is not where it was expected: {Dark(plain)}");
                Equal(0, Dark(sent), "dark letters are still readable");
            }
        });
    }
}
