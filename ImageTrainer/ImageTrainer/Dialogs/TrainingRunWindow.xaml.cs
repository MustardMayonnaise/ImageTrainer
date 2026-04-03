using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ImageTrainer.Models;
using Point = System.Windows.Point;

namespace ImageTrainer.Dialogs;

public partial class TrainingRunWindow : Window
{
    private const string AxisTag = "axis-visual";
    private const double PlotLeftMargin = 52.0;
    private const double PlotTopMargin = 8.0;
    private const double PlotRightMargin = 8.0;
    private const double PlotBottomMargin = 28.0;

    private readonly List<TrainingMetricItem> _metrics = [];
    private bool _isRunCompleted;

    public TrainingRunWindow()
    {
        InitializeComponent();
        ResetMetricSummary();
    }

    public event EventHandler? CancelRequested;

    public void SetJobRequest(string jobId, TrainingJobCreateRequest request)
    {
        JobIdTextBlock.Text = $"Job: {jobId}";
        var options = new JsonSerializerOptions { WriteIndented = true };
        RequestJsonTextBox.Text = JsonSerializer.Serialize(request, options);
        AddLog($"request sent: {jobId}");
    }

    public void SetStatus(string message, int? currentEpoch = null, int? totalEpoch = null)
    {
        StatusTextBlock.Text = message;
        AddLog(message);

        if (currentEpoch.HasValue && totalEpoch.HasValue && totalEpoch > 0)
        {
            var percent = Math.Clamp((currentEpoch.Value / (double)totalEpoch.Value) * 100.0, 0.0, 100.0);
            TrainingProgressBar.IsIndeterminate = false;
            TrainingProgressBar.Value = percent;
            EpochTextBlock.Text = $"{currentEpoch.Value} / {totalEpoch.Value}";
            return;
        }

        TrainingProgressBar.IsIndeterminate = true;
        EpochTextBlock.Text = "- / -";
    }

    public void SetMetrics(IReadOnlyList<TrainingMetricItem> metrics)
    {
        _metrics.Clear();
        _metrics.AddRange(metrics.OrderBy(x => x.Epoch));
        UpdateMetricSummary();
        RedrawCharts();
    }

    public void MarkRunCompleted(bool succeeded, string message)
    {
        _isRunCompleted = true;
        CancelOrCloseButton.Content = "Close";
        TrainingProgressBar.IsIndeterminate = false;
        TrainingProgressBar.Value = succeeded ? 100 : TrainingProgressBar.Value;
        SetStatus(message);
    }

    private void AddLog(string message)
    {
        var log = $"{DateTime.Now:HH:mm:ss}  {message}";
        EventLogListBox.Items.Insert(0, log);
        while (EventLogListBox.Items.Count > 200)
        {
            EventLogListBox.Items.RemoveAt(EventLogListBox.Items.Count - 1);
        }
    }

    private void RedrawCharts()
    {
        DrawLossChart();
        DrawScoreChart();
    }

    private void DrawLossChart()
    {
        TrainLossPolyline.Points.Clear();
        ValLossPolyline.Points.Clear();
        ClearAxisVisuals(LossCanvas);

        var plotRect = CreatePlotRect(LossCanvas);
        if (plotRect.Width <= 1 || plotRect.Height <= 1)
        {
            return;
        }

        if (_metrics.Count == 0)
        {
            DrawAxes(LossCanvas, plotRect, 0.0, 1.0, 1, 1, isPercentAxis: false);
            LossAxisInfoTextBlock.Text = "Y: Loss 0.0000 ~ 1.0000, X: Epoch 1";
            return;
        }

        var maxEpoch = Math.Max(1, _metrics.Max(x => x.Epoch));
        var trainValues = _metrics.Select(x => x.TrainLoss).Where(x => x.HasValue).Select(x => x!.Value);
        var valValues = _metrics.Select(x => x.ValLoss).Where(x => x.HasValue).Select(x => x!.Value);
        var values = trainValues.Concat(valValues).ToList();

        if (values.Count == 0)
        {
            values.Add(0.0);
        }

        var range = GetAdaptiveRange(values.Min(), values.Max(), lowerBound: 0.0, upperBound: null, minSpan: 0.02);
        DrawAxes(LossCanvas, plotRect, range.Min, range.Max, 1, maxEpoch, isPercentAxis: false);
        LossAxisInfoTextBlock.Text = $"Y: Loss {range.Min:0.0000} ~ {range.Max:0.0000}, X: Epoch 1 ~ {maxEpoch}";

        foreach (var metric in _metrics)
        {
            if (metric.TrainLoss.HasValue)
            {
                AddPoint(TrainLossPolyline, plotRect, metric.Epoch, maxEpoch, metric.TrainLoss.Value, range.Min, range.Max);
            }

            if (metric.ValLoss.HasValue)
            {
                AddPoint(ValLossPolyline, plotRect, metric.Epoch, maxEpoch, metric.ValLoss.Value, range.Min, range.Max);
            }
        }
    }

    private void DrawScoreChart()
    {
        AccuracyPolyline.Points.Clear();
        PrecisionPolyline.Points.Clear();
        RecallPolyline.Points.Clear();
        F1Polyline.Points.Clear();
        ClearAxisVisuals(AccuracyCanvas);

        var plotRect = CreatePlotRect(AccuracyCanvas);
        if (plotRect.Width <= 1 || plotRect.Height <= 1)
        {
            return;
        }

        if (_metrics.Count == 0)
        {
            DrawAxes(AccuracyCanvas, plotRect, 0.0, 1.0, 1, 1, isPercentAxis: true);
            AccuracyAxisInfoTextBlock.Text = "Y: Score(%) 0.00 ~ 100.00, X: Epoch 1";
            return;
        }

        var maxEpoch = Math.Max(1, _metrics.Max(x => x.Epoch));
        var values = _metrics.SelectMany(x => new[] { x.Accuracy, x.Precision, x.Recall, x.F1Score })
            .Where(x => x.HasValue)
            .Select(x => Math.Clamp(x!.Value, 0.0, 1.0))
            .ToList();

        if (values.Count == 0)
        {
            values.Add(0.0);
        }

        var range = GetAdaptiveRange(values.Min(), values.Max(), lowerBound: 0.0, upperBound: 1.0, minSpan: 0.10);
        DrawAxes(AccuracyCanvas, plotRect, range.Min, range.Max, 1, maxEpoch, isPercentAxis: true);
        AccuracyAxisInfoTextBlock.Text =
            $"Y: Score(%) {range.Min * 100.0:0.00} ~ {range.Max * 100.0:0.00}, X: Epoch 1 ~ {maxEpoch}";

        foreach (var metric in _metrics)
        {
            if (metric.Accuracy.HasValue)
            {
                AddPoint(AccuracyPolyline, plotRect, metric.Epoch, maxEpoch, Math.Clamp(metric.Accuracy.Value, 0.0, 1.0), range.Min, range.Max);
            }

            if (metric.Precision.HasValue)
            {
                AddPoint(PrecisionPolyline, plotRect, metric.Epoch, maxEpoch, Math.Clamp(metric.Precision.Value, 0.0, 1.0), range.Min, range.Max);
            }

            if (metric.Recall.HasValue)
            {
                AddPoint(RecallPolyline, plotRect, metric.Epoch, maxEpoch, Math.Clamp(metric.Recall.Value, 0.0, 1.0), range.Min, range.Max);
            }

            if (metric.F1Score.HasValue)
            {
                AddPoint(F1Polyline, plotRect, metric.Epoch, maxEpoch, Math.Clamp(metric.F1Score.Value, 0.0, 1.0), range.Min, range.Max);
            }
        }
    }

    private static (double Min, double Max) GetAdaptiveRange(
        double dataMin,
        double dataMax,
        double lowerBound,
        double? upperBound,
        double minSpan)
    {
        if (double.IsNaN(dataMin) || double.IsInfinity(dataMin))
        {
            dataMin = lowerBound;
        }

        if (double.IsNaN(dataMax) || double.IsInfinity(dataMax))
        {
            dataMax = lowerBound + minSpan;
        }

        if (dataMax < dataMin)
        {
            (dataMin, dataMax) = (dataMax, dataMin);
        }

        var span = dataMax - dataMin;
        if (span < minSpan)
        {
            var center = (dataMin + dataMax) / 2.0;
            dataMin = center - (minSpan / 2.0);
            dataMax = center + (minSpan / 2.0);
            span = minSpan;
        }

        var padding = span * 0.15;
        if (span <= minSpan * 1.5)
        {
            padding = Math.Max(span * 0.8, minSpan * 0.6);
        }

        var min = dataMin - padding;
        var max = dataMax + padding;

        min = Math.Max(lowerBound, min);
        if (upperBound.HasValue)
        {
            max = Math.Min(upperBound.Value, max);
        }

        if (max - min < minSpan)
        {
            var center = (min + max) / 2.0;
            min = center - (minSpan / 2.0);
            max = center + (minSpan / 2.0);
            min = Math.Max(lowerBound, min);
            if (upperBound.HasValue)
            {
                max = Math.Min(upperBound.Value, max);
            }
        }

        if (max <= min)
        {
            max = min + minSpan;
            if (upperBound.HasValue && max > upperBound.Value)
            {
                max = upperBound.Value;
                min = Math.Max(lowerBound, max - minSpan);
            }
        }

        return (min, max);
    }

    private static Rect CreatePlotRect(Canvas canvas)
    {
        var width = Math.Max(1.0, canvas.ActualWidth - PlotLeftMargin - PlotRightMargin);
        var height = Math.Max(1.0, canvas.ActualHeight - PlotTopMargin - PlotBottomMargin);
        return new Rect(PlotLeftMargin, PlotTopMargin, width, height);
    }

    private static void AddPoint(
        Polyline polyline,
        Rect plotRect,
        int epoch,
        int maxEpoch,
        double value,
        double yMin,
        double yMax)
    {
        var xRatio = maxEpoch <= 1 ? 0.5 : (epoch - 1) / (double)Math.Max(1, maxEpoch - 1);
        var yRatio = Math.Clamp((value - yMin) / Math.Max(1e-9, yMax - yMin), 0.0, 1.0);

        var x = plotRect.Left + (xRatio * plotRect.Width);
        var y = plotRect.Bottom - (yRatio * plotRect.Height);
        polyline.Points.Add(new Point(x, y));
    }

    private static void ClearAxisVisuals(Canvas canvas)
    {
        for (var i = canvas.Children.Count - 1; i >= 0; i--)
        {
            if (canvas.Children[i] is not FrameworkElement element)
            {
                continue;
            }

            if (!Equals(element.Tag, AxisTag))
            {
                continue;
            }

            canvas.Children.RemoveAt(i);
        }
    }

    private static void DrawAxes(
        Canvas canvas,
        Rect plotRect,
        double yMin,
        double yMax,
        int xMin,
        int xMax,
        bool isPercentAxis)
    {
        AddLine(canvas, plotRect.Left, plotRect.Top, plotRect.Left, plotRect.Bottom, Brushes.DimGray, 1.0, null);
        AddLine(canvas, plotRect.Left, plotRect.Bottom, plotRect.Right, plotRect.Bottom, Brushes.DimGray, 1.0, null);

        const int yTicks = 4;
        for (var i = 0; i <= yTicks; i++)
        {
            var ratio = i / (double)yTicks;
            var y = plotRect.Top + (ratio * plotRect.Height);
            var value = yMax - (ratio * (yMax - yMin));
            AddLine(canvas, plotRect.Left, y, plotRect.Right, y, new SolidColorBrush(Color.FromRgb(225, 230, 236)), 0.8, [2, 2]);

            var label = isPercentAxis ? $"{value * 100.0:0.##}" : $"{value:0.####}";
            AddText(canvas, label, 2.0, y - 9.0, Brushes.DimGray);
        }

        var xTickCount = xMax <= xMin ? 1 : Math.Min(6, xMax - xMin + 1);
        for (var i = 0; i < xTickCount; i++)
        {
            var ratio = xTickCount == 1 ? 0.0 : i / (double)(xTickCount - 1);
            var x = plotRect.Left + (ratio * plotRect.Width);
            var epoch = xTickCount == 1 ? xMin : (int)Math.Round(xMin + ratio * (xMax - xMin));

            AddLine(canvas, x, plotRect.Top, x, plotRect.Bottom, new SolidColorBrush(Color.FromRgb(235, 240, 245)), 0.8, [2, 2]);
            AddText(canvas, epoch.ToString(), x - 10.0, plotRect.Bottom + 4.0, Brushes.DimGray);
        }
    }

    private static void AddLine(
        Canvas canvas,
        double x1,
        double y1,
        double x2,
        double y2,
        Brush brush,
        double thickness,
        DoubleCollection? dashArray)
    {
        var line = new Line
        {
            X1 = x1,
            Y1 = y1,
            X2 = x2,
            Y2 = y2,
            Stroke = brush,
            StrokeThickness = thickness,
            Tag = AxisTag
        };

        if (dashArray is not null)
        {
            line.StrokeDashArray = dashArray;
        }

        canvas.Children.Add(line);
    }

    private static void AddText(Canvas canvas, string text, double left, double top, Brush foreground)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = 11,
            Foreground = foreground,
            Tag = AxisTag
        };
        Canvas.SetLeft(label, left);
        Canvas.SetTop(label, top);
        canvas.Children.Add(label);
    }

    private void UpdateMetricSummary()
    {
        if (_metrics.Count == 0)
        {
            ResetMetricSummary();
            return;
        }

        var latest = _metrics[^1];
        var trainLossValues = _metrics.Select(x => x.TrainLoss ?? 0.0).ToList();
        var valLossValues = _metrics.Select(x => x.ValLoss ?? 0.0).ToList();

        LossSummaryTextBlock.Text =
            $"Latest TrainLoss={FormatNumber(latest.TrainLoss)}  ValLoss={FormatNumber(latest.ValLoss)}";
        LossRangeTextBlock.Text =
            $"Min/Max Train={trainLossValues.Min():0.0000}/{trainLossValues.Max():0.0000}  " +
            $"Val={valLossValues.Min():0.0000}/{valLossValues.Max():0.0000}";

        AccuracySummaryTextBlock.Text =
            $"ACC={FormatPercent(latest.Accuracy)}  PRE={FormatPercent(latest.Precision)}  " +
            $"REC={FormatPercent(latest.Recall)}  F1={FormatPercent(latest.F1Score)}";
        ScoreSummaryTextBlock.Text =
            $"Best ACC={FormatPercent(_metrics.Max(x => x.Accuracy ?? 0.0))}  " +
            $"Best PRE={FormatPercent(_metrics.Max(x => x.Precision ?? 0.0))}  " +
            $"Best REC={FormatPercent(_metrics.Max(x => x.Recall ?? 0.0))}  " +
            $"Best F1={FormatPercent(_metrics.Max(x => x.F1Score ?? 0.0))}";
    }

    private void ResetMetricSummary()
    {
        LossSummaryTextBlock.Text = "Latest TrainLoss=-  ValLoss=-";
        LossRangeTextBlock.Text = "Min/Max Train=-/-  Val=-/-";
        LossAxisInfoTextBlock.Text = "Y: Loss, X: Epoch";
        AccuracyAxisInfoTextBlock.Text = "Y: Score(%) 0~100, X: Epoch";
        AccuracySummaryTextBlock.Text = "ACC=-  PRE=-  REC=-  F1=-";
        ScoreSummaryTextBlock.Text = "Best ACC=-  Best PRE=-  Best REC=-  Best F1=-";
    }

    private static string FormatNumber(double? value)
    {
        return value.HasValue ? value.Value.ToString("0.0000") : "-";
    }

    private static string FormatPercent(double? value)
    {
        return value.HasValue ? (value.Value * 100.0).ToString("0.00") + "%" : "-";
    }

    private void Canvas_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        RedrawCharts();
    }

    private void Window_OnLoaded(object sender, RoutedEventArgs e)
    {
        RedrawCharts();
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_isRunCompleted)
        {
            Close();
            return;
        }

        CancelRequested?.Invoke(this, EventArgs.Empty);
        SetStatus("cancel requested");
    }
}
