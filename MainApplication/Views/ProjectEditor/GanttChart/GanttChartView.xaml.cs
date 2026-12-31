using System.ComponentModel;
using System.Windows.Input;
using System.Windows;
using System.Windows.Threading;
using MainApplication.ViewModels.GanttChartModel;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MainApplication.Helpers;
using MainApplication.ViewModels.ProjectModel;

namespace MainApplication.Views.ProjectEditor.GanttChart
{
    /// <summary>
    /// ガントチャートView
    /// </summary>
    public partial class GanttChartView : UserControl
    {
        private GanttChartViewModel? _subscribedViewModel;
        private ProjectViewModel? _projectViewModel;

        /// <summary>
        /// GanttChartViewを初期化する
        /// </summary>
        public GanttChartView()
        {
            InitializeComponent();
            Loaded += GanttChartView_Loaded;
            DataContextChanged += GanttChartView_DataContextChanged;
            // Direct scrollbar, keyboard and pointer actions take precedence
            // over a queued restoration.
            PreviewMouseDown += (_, _) => (DataContext as GanttChartViewModel)?.CancelViewportRestore();
            PreviewKeyDown += (_, _) => (DataContext as GanttChartViewModel)?.CancelViewportRestore();
        }

        // A scrollbar's thumb/track need not take keyboard focus by default.
        // Focus the bar when clicked, without consuming mouse scrolling or dragging.
        private void ChartScrollBar_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is ScrollBar bar)
                bar.Focus();
        }

        /// <summary>
        /// 表示完了時にタスクへの移動、位置の復元、現在日付への移動を順に判定する
        /// </summary>
        /// <param name="sender">イベント送信元</param>
        /// <param name="e">イベント引数</param>
        private void GanttChartView_Loaded(object sender, RoutedEventArgs e)
        {
            _projectViewModel = VisualTreeUtils.FindParentViewModel<ProjectViewModel>(this);
            if (DataContext is not GanttChartViewModel viewModel) return;
            var resumed = viewModel.ResumeViewport();
            if (viewModel.HasPendingTaskScroll)
            {
                viewModel.CancelViewportRestore();
                ScrollToRequestedTask();
            }
            else if (resumed)
            {
                // Wait for the queued background refresh and size changes.
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (ReferenceEquals(DataContext, viewModel))
                        viewModel.CompleteViewportRestore();
                }), DispatcherPriority.ContextIdle);
            }
            else
                ScrollToToday();
        }

        /// <summary>
        /// DataContext変更時にViewModelのスクロール要求を監視する
        /// </summary>
        /// <param name="sender">イベント送信元</param>
        /// <param name="e">イベント引数</param>
        private void GanttChartView_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_subscribedViewModel != null)
            {
                _subscribedViewModel.PropertyChanged -= GanttChartViewModel_PropertyChanged;
            }

            _subscribedViewModel = e.NewValue as GanttChartViewModel;
            if (_subscribedViewModel != null)
            {
                _subscribedViewModel.PropertyChanged += GanttChartViewModel_PropertyChanged;
            }
        }

        /// <summary>
        /// ViewModelからの現在日付スクロール要求を処理する
        /// </summary>
        /// <param name="sender">イベント送信元</param>
        /// <param name="e">イベント引数</param>
        private void GanttChartViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(GanttChartViewModel.ScrollToTodayRequestCount))
            {
                ScrollToToday();
            }

            if (e.PropertyName == nameof(GanttChartViewModel.ScrollToTaskRequestCount))
            {
                ScrollToRequestedTask();
            }
        }

        /// <summary>
        /// チャート表示領域のサイズ変更をViewModelへ反映する
        /// </summary>
        /// <param name="sender">イベント送信元</param>
        /// <param name="e">イベント引数</param>
        private void ChartBodyViewport_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (DataContext is GanttChartViewModel viewModel)
            {
                viewModel.SetViewportChartWidth(e.NewSize.Width);
                viewModel.SetViewportChartHeight(e.NewSize.Height);
            }
        }

        /// <summary>
        /// ホイール操作時にチャート部分のスクロールを制御する
        /// </summary>
        /// <param name="sender">イベント送信元</param>
        /// <param name="e">イベント引数</param>
        private void GanttChartViewport_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (DataContext is not GanttChartViewModel viewModel)
            {
                return;
            }

            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                var anchorX = e.GetPosition(ChartBodyViewport).X;
                var factor = e.Delta > 0 ? 1.1 : 1.0 / 1.1;
                viewModel.ZoomHorizontal(factor, anchorX);
                e.Handled = true;
                return;
            }

            if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
            {
                viewModel.ScrollBy(-e.Delta, 0.0);
                e.Handled = true;
                return;
            }

            viewModel.ScrollBy(0.0, -e.Delta);
            e.Handled = true;
        }

        /// <summary>
        /// ガントチャート上のタスク行またはバー選択をViewModelへ通知する
        /// </summary>
        /// <param name="sender">イベント送信元</param>
        /// <param name="e">マウスイベント引数</param>
        private void GanttTaskItem_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (DataContext is GanttChartViewModel viewModel &&
                sender is FrameworkElement element &&
                element.DataContext is GanttTaskItemViewModel task)
            {
                viewModel.SelectTask(task);
                e.Handled = true;
            }
        }

        /// <summary>
        /// ガントチャート行の右クリック時に依存関係編集へのジャンプメニューを表示する
        /// </summary>
        /// <param name="sender">イベント送信元</param>
        /// <param name="e">マウスイベント引数</param>
        private void GanttTaskItem_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (DataContext is not GanttChartViewModel viewModel ||
                sender is not FrameworkElement element ||
                element.DataContext is not GanttTaskItemViewModel task)
            {
                return;
            }

            _projectViewModel ??= VisualTreeUtils.FindParentViewModel<ProjectViewModel>(this);
            viewModel.SelectTask(task);

            var menu = new ContextMenu
            {
                PlacementTarget = element
            };
            var item = new MenuItem
            {
                Header = "依存関係編集で表示"
            };
            item.Click += (_, _) => _projectViewModel?.ShowTaskInDependencyEditor(task.Node);
            menu.Items.Add(item);
            menu.IsOpen = true;
            e.Handled = true;
        }

        /// <summary>
        /// レイアウト完了後に現在日付へ横スクロールする
        /// </summary>
        private void ScrollToToday()
        {
            if (DataContext is not GanttChartViewModel viewModel)
            {
                return;
            }

            Dispatcher.BeginInvoke(
                viewModel.ScrollToToday,
                DispatcherPriority.Loaded
            );
        }

        /// <summary>
        /// レイアウト完了後に指定タスクへスクロールする
        /// </summary>
        private void ScrollToRequestedTask()
        {
            if (DataContext is not GanttChartViewModel viewModel)
            {
                return;
            }

            Dispatcher.BeginInvoke(
                viewModel.ScrollToRequestedTask,
                DispatcherPriority.ContextIdle
            );
        }
    }
}

/* --- End of file --- */
