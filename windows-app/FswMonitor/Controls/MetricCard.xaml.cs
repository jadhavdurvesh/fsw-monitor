using FswMonitor.Core;
using Microsoft.UI.Xaml.Controls;
using Color = Windows.UI.Color;

namespace FswMonitor.Controls;

public sealed partial class MetricCard : UserControl
{
    public MetricCard() => InitializeComponent();

    public LineChart ChartControl => Chart;

    public void Configure(string title, string unit, Color accent, IReadOnlyList<Sample> source, params ChartSeries[] series)
    {
        TitleText.Text = title;
        UnitText.Text = unit;
        Dot.Fill = Ui.Brush(accent);
        Chart.Compact = true;
        Chart.WindowSeconds = 60;
        Chart.Source = source;
        Chart.Unit = unit;
        Chart.Series.Clear();
        Chart.Series.AddRange(series);
    }

    public void SetValue(string value, string sub)
    {
        ValueText.Text = value;
        SubText.Text = sub;
        Chart.Refresh();
    }
}
