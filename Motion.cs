using System.Numerics;
using CommunityToolkit.WinUI.Animations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI.ViewManagement;

namespace Nawa;

/// <summary>The app's animations. All of them are skipped when Windows animation effects are off.</summary>
public static class Motion
{
    public static bool Enabled { get; } = new UISettings().AnimationsEnabled;

    /// <summary>Slides and fades an element in whenever it's shown. It goes at once when hidden.</summary>
    public static void AnimateEntrance(UIElement element)
    {
        if (!Enabled) return;
        Implicit.SetShowAnimations(element, new ImplicitAnimationSet
        {
            new OpacityAnimation { From = 0, To = 1, Duration = TimeSpan.FromMilliseconds(200) },
            new TranslationAnimation
            {
                From = "0,16,0", To = "0,0,0", Duration = TimeSpan.FromMilliseconds(300),
                EasingType = EasingType.Cubic, EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseOut,
            },
        });
    }

    public static void FadeIn(UIElement element)
    {
        element.Opacity = 1;
        if (Enabled) AnimationBuilder.Create().Opacity(from: 0, to: 1, duration: TimeSpan.FromMilliseconds(250)).Start(element);
    }

    public static void Zoom(UIElement element, double scale)
    {
        if (!Enabled) return;
        Center(element);
        AnimationBuilder.Create().Scale(to: scale, duration: TimeSpan.FromMilliseconds(250)).Start(element);
    }

    // Set on the composition visual, as the toolkit does. WinUI throws if UIElement.CenterPoint or
    // UIElement.Scale is mixed with toolkit animations on the same element.
    private static void Center(UIElement element) =>
        ElementCompositionPreview.GetElementVisual(element).CenterPoint = new Vector3(element.ActualSize / 2, 0);
}
