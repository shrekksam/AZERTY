using System.Windows;
using System.Windows.Controls;

namespace OkScript.App.Controls;

public partial class WorkflowPortControl : UserControl
{
    public static readonly DependencyProperty LabelProperty =
        DependencyProperty.Register(nameof(Label), typeof(string), typeof(WorkflowPortControl),
            new PropertyMetadata(string.Empty, OnLabelChanged));

    public WorkflowPortControl()
    {
        InitializeComponent();
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    private static void OnLabelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is WorkflowPortControl control && control.LabelText is not null)
            control.LabelText.Text = e.NewValue as string ?? string.Empty;
    }
}
