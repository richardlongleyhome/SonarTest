using System.Windows;
using System.Windows.Controls;

namespace Sonar.Viewer;

public partial class RetuneWindow : Window
{
    public RetuneWindow() => InitializeComponent();

    public int Minutes => int.Parse((string)((ComboBoxItem)MinutesBox.SelectedItem).Tag);

    private void Start_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
