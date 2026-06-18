using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using YoseiGenso.ViewModels;

namespace YoseiGenso
{
    public partial class MainWindow : Window
    {
        private readonly DispatcherTimer _uiTimer;
        private readonly MainViewModel _viewModel;

        public MainWindow()
        {
            InitializeComponent();
            _viewModel = (MainViewModel)DataContext;

            _uiTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(30)
            };
            _uiTimer.Tick += UpdateVisuals;
            _uiTimer.Start();
        }

        private void UpdateVisuals(object? sender, EventArgs e)
        {
            var (inPeak, outPeak) = _viewModel.GetLevels();
            InMeter.Value = inPeak;
            OutMeter.Value = outPeak;

            var wave = _viewModel.GetWaveform();
            if (wave.Length == 0) return;

            PointCollection points = new PointCollection();
            double width = WaveformLine.ActualWidth;
            double height = WaveformLine.ActualHeight;
            if (width == 0 || height == 0) return;

            double centerY = height / 2;
            int step = Math.Max(1, wave.Length / 400);

            for (int i = 0; i < wave.Length; i += step)
            {
                double x = (double)i / wave.Length * width;
                double y = centerY - (wave[i] * centerY);
                points.Add(new Point(x, y));
            }

            WaveformLine.Points = points;
        }

        // ====== Double Click to Edit Logic ======

        private void ParameterText_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2 && sender is TextBlock textBlock)
            {
                var editBoxName = textBlock.Tag?.ToString();
                if (string.IsNullOrEmpty(editBoxName)) return;

                if (FindName(editBoxName) is TextBox editBox)
                {
                    textBlock.Visibility = Visibility.Collapsed;
                    editBox.Visibility = Visibility.Visible;

                    // 現在の値をTextBoxに反映
                    editBox.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();

                    editBox.Focus();
                    editBox.SelectAll();
                }
            }
        }

        private void ParameterEdit_LostFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox editBox) CommitEdit(editBox);
        }

        private void ParameterEdit_KeyDown(object sender, KeyEventArgs e)
        {
            if (sender is TextBox editBox)
            {
                if (e.Key == Key.Enter)
                {
                    CommitEdit(editBox);
                }
                else if (e.Key == Key.Escape)
                {
                    CancelEdit(editBox);
                }
            }
        }

        private void CommitEdit(TextBox editBox)
        {
            // 入力された値をViewModelへ反映
            var binding = editBox.GetBindingExpression(TextBox.TextProperty);
            binding?.UpdateSource();

            // 無効な文字列（abc等）が入力された場合は元に戻す
            if (binding?.HasError == true)
            {
                binding.UpdateTarget();
            }

            RestoreDisplay(editBox);
        }

        private void CancelEdit(TextBox editBox)
        {
            // 編集をキャンセルして元の値に戻す
            editBox.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
            RestoreDisplay(editBox);
        }

        private void RestoreDisplay(TextBox editBox)
        {
            editBox.Visibility = Visibility.Collapsed;
            var textBlockName = editBox.Name.Replace("Edit", "Display");
            if (FindName(textBlockName) is TextBlock textBlock)
            {
                textBlock.Visibility = Visibility.Visible;
            }
        }
    }
}