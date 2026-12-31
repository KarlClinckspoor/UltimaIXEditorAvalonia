using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Interactivity;
using U9Editor.Core;

namespace U9Editor.App
{
    // The card in the view's corner that says what the selected object is and does.
    public partial class MainWindow
    {
        void InitAbout() => AboutItem.IsChecked = settings.DescribeSelection;

        void OnToggleAbout(object sender, RoutedEventArgs e)
        {
            settings.DescribeSelection = AboutItem.IsChecked;
            settings.Save();
            ShowAbout(selected);
        }

        /// <summary>Not for several objects, and not while a scene plays or a measurement has that corner.</summary>
        void ShowAbout(SceneObject o)
        {
            bool on = settings.DescribeSelection && o != null && editor != null && !o.Source.Removed && View.Selection.Count <= 1 && sceneTimer == null && !MeasurePanel.IsVisible;
            AboutPanel.IsVisible = on;
            if (!on) return;
            var about = new ObjectAbout
            {
                Nonfixed = editor.Nonfixed, KindOf = n => characters != null && n < characters.Count ? characters[n].Kind : -1, Names = typeNames, Types = typeTable, Scripts = triggerScripts, Words = triggerNames, Highways = highways,
                Links = (LinksList.ItemsSource as List<LinkItem>)?.Select(l => l.Link).ToList() ?? new List<MapLink>(),
                Scenes = sceneEntries, MapName = n => maps.FirstOrDefault(m => m.Number == n)?.Name,
            };
            var (title, lines) = about.Of(o.Source, o.Kind);
            AboutTitle.Text = title;
            AboutText.Text = string.Join("\n", lines);
        }
    }
}
