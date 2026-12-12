using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;

namespace KeyMapADB.Views;

public partial class RunPage : UserControl
{
    private MainViewModel? _vm;

    public RunPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _vm = DataContext as MainViewModel;
        if (_vm is null)
        {
            return;
        }

        _vm.Logs.CollectionChanged += LogsOnCollectionChanged;
        ScrollToEnd();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.Logs.CollectionChanged -= LogsOnCollectionChanged;
            _vm = null;
        }
    }

    private void LogsOnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (AutoScroll.IsChecked == true)
        {
            ScrollToEnd();
        }
    }

    private void ScrollToEnd()
    {
        if (_vm?.Logs.Count > 0)
        {
            LogList.ScrollIntoView(_vm.Logs[^1]);
        }
    }
}