using System;
using System.Linq;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace Shelf;

public sealed partial class Main
{
    readonly UISettings preferences = new();

    void TitleReady(object sender, RoutedEventArgs e)
    {
        var template = (FrameworkElement)VisualTreeHelper.GetChild(Bar, 0);
        foreach (var name in new[] { "PART_BackButton", "PART_PaneToggleButton" })
            if (template.FindName(name) is Button button) ObserveButton(button);
    }

    // Title bar and initially collapsed buttons may not have a template at Loaded.
    void ObserveButton(ButtonBase button)
    {
        var token = button.RegisterPropertyChangedCallback(ButtonBase.IsPressedProperty,
            (_, _) => Animate(button, button.IsPressed, .96f));
        button.Unloaded += Detach;
        void Detach(object sender, RoutedEventArgs args)
        {
            button.UnregisterPropertyChangedCallback(ButtonBase.IsPressedProperty, token);
            button.Unloaded -= Detach;
            ElementCompositionPreview.GetElementVisual(button).Scale = Vector3.One;
        }
    }

    // Follow native input states, leaving capture, keyboard activation and Click to WinUI.
    void PressReady(object sender, RoutedEventArgs e)
    {
        var control = (Control)sender;
        if (control is ButtonBase button && VisualTreeHelper.GetChildrenCount(control)==0)
        {
            ObserveButton(button);
            return;
        }
        var root = (FrameworkElement)VisualTreeHelper.GetChild(control, 0);
        if (control is NavigationViewItem && root.FindName("NavigationViewItemPresenter") is Control presenter)
            root = (FrameworkElement)VisualTreeHelper.GetChild(presenter, 0);

        var group = VisualStateManager.GetVisualStateGroups(root)
            .FirstOrDefault(g => g.Name is "CommonStates" or "PointerStates");
        if (group == null) return;
        float depth = control.Tag as string == "Cover" ? .975f :
            control is NavigationViewItem ? .98f : .96f;
        bool down = false;
        group.CurrentStateChanged += Changed;
        control.Unloaded += Detach;

        void Changed(object source, VisualStateChangedEventArgs args)
        {
            bool pressed = args.NewState?.Name is "Pressed" or "PressedSelected";
            if (down == pressed) return;
            down = pressed;
            Animate(root, pressed, depth);
        }

        void Detach(object source, RoutedEventArgs args)
        {
            group.CurrentStateChanged -= Changed;
            control.Unloaded -= Detach;
            ElementCompositionPreview.GetElementVisual(root).Scale = Vector3.One;
        }
    }

    void Animate(FrameworkElement target, bool pressed, float depth)
    {
        var visual = ElementCompositionPreview.GetElementVisual(target);
        if (!preferences.AnimationsEnabled)
        {
            visual.Scale = Vector3.One;
            return;
        }
        // Omitting keyframe zero lets the compositor reverse from the current scale.
        visual.CenterPoint = new Vector3(target.ActualSize / 2, 0);
        var motion = visual.Compositor.CreateVector3KeyFrameAnimation();
        var ease = visual.Compositor.CreateCubicBezierEasingFunction(new(.18f,.72f), new(.34f,1));
        motion.Duration = TimeSpan.FromMilliseconds(pressed?65:105);
        motion.InsertKeyFrame(1, pressed ? new Vector3(depth,depth,1) : Vector3.One, ease);
        visual.StartAnimation("Scale", motion);
    }
}
