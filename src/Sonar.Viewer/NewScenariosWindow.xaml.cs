using System.Windows;
using System.Windows.Controls;
using Sonar.Core;

namespace Sonar.Viewer;

public partial class NewScenariosWindow : Window
{
    public NewScenariosWindow(bool hasScenarios)
    {
        InitializeComponent();
        foreach (ComboBoxItem item in CountBox.Items)
        {
            int variations = int.Parse((string)item.Tag);
            string note = variations switch { 1 => " (each pairing once, close range only)", 3 => " (close, medium and long range)", _ => "" };
            item.Content = $"{variations * Movements.Ship.Count * Movements.Submarine.Count}{note}";
        }
        AddButton.IsEnabled = ReplaceButton.IsEnabled = hasScenarios;
    }

    public int Seed { get; } = Random.Shared.Next(1, int.MaxValue);
    public int Variations => int.Parse((string)((ComboBoxItem)CountBox.SelectedItem).Tag);
    public bool Replace => ReplaceButton.IsChecked == true;

    private void Create_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
