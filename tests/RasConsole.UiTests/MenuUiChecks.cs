using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Input;
using RasConsole.Desktop;

internal static class MenuUiChecks
{
    internal static async Task RunAsync(MainWindow main, string root, Action<bool, string> check)
    {
        var menu = main.MoreButton.ContextMenu; var importEnabled = main.ImportButton.IsEnabled;
        async Task Idle() => await main.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Color ColorOf(Brush brush) => ((SolidColorBrush)brush).Color;
        RenderTargetBitmap Capture(FrameworkElement element, string name)
        {
            element.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(element); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(root, "artifacts", "ui", name + ".png")); encoder.Save(stream); return bitmap;
        }
        try
        {
            main.Show(); main.Activate(); await Idle();
            menu.PlacementTarget = main.MoreButton; menu.IsOpen = true; await Idle();
            main.ProfileActionsMenu.IsSubmenuOpen = true; await Idle();
            main.ProfileActionsMenu.ApplyTemplate();
            var popup = (Popup)main.ProfileActionsMenu.Template.FindName("PART_Popup", main.ProfileActionsMenu);
            foreach (var theme in new[] { "Dark", "Light", "Dark" })
            {
                App.SetTheme(theme); main.ImportButton.IsEnabled = false; await Idle();
                var surface = (Border)menu.Template.FindName("MenuSurface", menu);
                var submenu = (Border)popup.Child;
                var expected = ColorOf((Brush)main.FindResource("Surface"));
                check(ColorOf(surface.Background) == expected && ColorOf(submenu.Background) == expected && popup.IsOpen, "root and open profile submenu follow theme changes " + theme);
                check(ColorOf(main.ExportButton.Foreground) == ColorOf((Brush)main.FindResource("Ink")) && ColorOf(main.ImportButton.Foreground) == ColorOf((Brush)main.FindResource("Muted")), "enabled and disabled menu labels use theme colors " + theme);
                Capture(menu, "menu-root-" + theme.ToLowerInvariant()); var image = Capture(submenu, "menu-profile-" + theme.ToLowerInvariant());
                if (theme == "Dark")
                {
                    var pixels = new byte[image.PixelWidth * image.PixelHeight * 4]; image.CopyPixels(pixels, image.PixelWidth * 4, 0); var white = 0;
                    for (var i = 0; i < pixels.Length; i += 4) if (pixels[i] > 220 && pixels[i + 1] > 220 && pixels[i + 2] > 220 && pixels[i + 3] > 220) white++;
                    check(white < image.PixelWidth * image.PixelHeight / 5, "dark submenu render has no white surface");
                }
                check(((FrameworkElement)main.ProfileActionsMenu.Template.FindName("SubmenuArrow", main.ProfileActionsMenu)).Visibility == Visibility.Visible, "profile submenu retains its arrow " + theme);
            }
            var sample = new MenuItem { Header = "Проверка отметки", IsCheckable = true, IsChecked = true }; menu.Items.Add(sample); await Idle();
            check(((FrameworkElement)sample.Template.FindName("Checkmark", sample)).Visibility == Visibility.Visible, "menu template retains checkmarks");
            menu.Items.Remove(sample);
            void Key(MenuItem item, Key key)
            {
                var source = PresentationSource.FromVisual(item);
                item.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.KeyDownEvent });
            }
            main.ImportButton.IsEnabled = importEnabled;
            main.ProfileActionsMenu.IsSubmenuOpen = false; main.ProfileActionsMenu.Focus();
            Key(main.ProfileActionsMenu, System.Windows.Input.Key.Right); await Idle();
            check(main.ProfileActionsMenu.IsSubmenuOpen, "right arrow opens the profile submenu");
            main.ExportButton.Focus(); Key(main.ExportButton, System.Windows.Input.Key.Left); await Idle();
            check(!main.ProfileActionsMenu.IsSubmenuOpen, "left arrow returns from the profile submenu");
        }
        finally { main.ImportButton.IsEnabled = importEnabled; main.ProfileActionsMenu.IsSubmenuOpen = false; menu.IsOpen = false; main.Hide(); App.SetTheme("Dark"); }
    }
}

