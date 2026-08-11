# `src/CurveAlign.App/Views/MainWindow.xaml.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        SetDetailedView(false);
        try
        {
            await _viewModel.InitializeAsync();
            LocalizeResultHeaders();
            _initializationCompleted.TrySetResult();
        }
        catch (Exception exception)
        {
            _initializationCompleted.TrySetException(exception);
            if (!_viewModel.IsScreenshotMode)
            {
                await ShowErrorAsync(exception.Message, "CurveAlign");
                if (_viewModel.SettingsLoadFailed)
                    Close();
            }
        }
    }

    internal void SetMinimumDetailedSizeForScreenshot()
    {
        if (!_viewModel.IsScreenshotMode)
            throw new InvalidOperationException("Screenshot mode is required.");
        SetDetailedView(true);
        Width = MinWidth;
        Height = MinHeight;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_viewModel.IsInitializing)
        {
            e.Cancel = true;
            _closeWhenIdle = true;
            Hide();
            return;
        }
        if (_viewModel.IsBusy)
        {
            e.Cancel = true;
            if (_closeWhenIdle)
                return;
            _closeWhenIdle = true;
            if (!_viewModel.IsSmokeTestRunning)
                _viewModel.StopCommand.Execute(null);
            _ = ShowInformationAsync(
                _viewModel.L[
                    _viewModel.IsSmokeTestRunning
                        ? "smoke_close_wait"
                        : "run_close_wait"],
                "CurveAlign");
        }
    }

    private void OpenSettingsWindow()
    {
        var window = new SettingsWindow(_viewModel)
        {
            Owner = this,
        };
        _ = window.ShowDialog();
    }

    private void OpenHardwareInfoWindow()
    {
        var window = new HardwareInfoWindow(_viewModel)
        {
            Owner = this,
        };
        _ = window.ShowDialog();
    }

    private void OpenResultApplicationWindow()
    {
        var window = new ResultApplicationWindow(_viewModel)
        {
            Owner = this,
        };
        _ = window.ShowDialog();
    }

    private void OpenTuningCheckupWindow()
    {
        var window = new TuningCheckupWindow(_viewModel)
        {
            Owner = this,
        };
        window.TuningCurvesRequested += (_, _) => OpenDeviceTuningCurveWindow();
        _ = window.ShowDialog();
    }

    internal TuningCheckupWindow OpenTuningCheckupForScreenshot(bool narrow = false)
    {
        var window = new TuningCheckupWindow(_viewModel, screenshotFixture: true)
        {
            Owner = this,
        };
        if (narrow)
        {
            window.Width = 680;
            window.Height = 720;
        }
        window.Show();
        if (narrow)
            window.ShowEvidenceForScreenshot();
        return window;
    }

    private async void OpenDeviceTuningCurveWindow()
    {
        try
        {
            await _viewModel.StopHardwareActivityAsync(CancellationToken.None);
            var window = new DeviceTuningCurveWindow(_viewModel)
            {
                Owner = this,
            };
            _ = window.ShowDialog();
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(exception.Message, "CurveAlign");
        }
    }

    internal DeviceTuningCurveWindow OpenDeviceTuningCurveForScreenshot()
    {
        var window = new DeviceTuningCurveWindow(_viewModel)
        {
            Owner = this,
        };
        window.Show();
        return window;
    }

    private async void OpenSiliconQualityCurveWindow()
    {
        try
        {
            await _viewModel.StopHardwareActivityAsync(CancellationToken.None);
            var window = new SiliconQualityCurveWindow(_viewModel)
            {
                Owner = this,
            };
            _ = window.ShowDialog();
        }
        catch (Exception exception)
        {
            await ShowErrorAsync(exception.Message, "CurveAlign");
        }
    }

    internal SiliconQualityCurveWindow OpenSiliconQualityCurveForScreenshot()
    {
        var window = new SiliconQualityCurveWindow(_viewModel)
        {
            Owner = this,
        };
        window.Show();
        return window;
    }

    internal SettingsWindow OpenSettingsForScreenshot(int tabIndex)
    {
        var window = new SettingsWindow(_viewModel)
        {
            Owner = this,
        };
        window.SelectTab(tabIndex);
        window.Show();
        return window;
    }

    internal ConfirmationWindow OpenConfirmationForScreenshot()
    {
        var window = new ConfirmationWindow(
            _viewModel.L["start_warning"],
            _viewModel.L["run_confirm_title"],
            _viewModel.L.Language)
        { Owner = this };
        window.Show();
        return window;
    }

    internal ResultApplicationWindow OpenResultApplicationForScreenshot(
        ResultApplicationScreenshotFixture fixture)
    {
        _viewModel.PrepareResultApplicationForScreenshot(fixture);
        var window = new ResultApplicationWindow(_viewModel)
        {
            Owner = this,
        };
        window.PrepareForScreenshot(fixture);
        window.Show();
        return window;
    }

    internal Window OpenDialogForScreenshot(string option)
    {
        Window window = option switch
        {
            "--screenshot-error" => new NoticeWindow(
                _viewModel.L["ranking_invalid"],
                _viewModel.L["error"],
                _viewModel.L.Language,
                NoticeKind.Error),
            "--screenshot-information" => new NoticeWindow(
                _viewModel.L["ranking_empty_help"],
                _viewModel.L["core_ranking"],
                _viewModel.L.Language,
                NoticeKind.Information),
            "--screenshot-completion" => new NoticeWindow(
                _viewModel.L.Format(
                    "session_cancelled",
                    _viewModel.L["fmax_restored_suffix"]),
                "CurveAlign",
                _viewModel.L.Language,
                NoticeKind.Information),
            "--screenshot-phrase" => new PhraseConfirmationWindow(
                _viewModel.L["phrase_prompt"],
                "I UNDERSTAND",
                _viewModel.L["phrase_title"],
                _viewModel.L.Language),
            "--screenshot-sampling" => new CustomSamplingWindow(_viewModel),
            "--screenshot-co-floor" => new CustomCoFloorWindow(_viewModel),
            _ => throw new ArgumentOutOfRangeException(nameof(option)),
        };
        window.Owner = this;
        window.Show();
        return window;
    }

    private void AddProfileColumn(string header)
    {
        if (ResultsGrid.Columns.Any(column => Equals(column.Header, header)))
            return;
        ResultsGrid.Columns.Insert(ResultsGrid.Columns.Count - 1, new DataGridTextColumn
        {
            Header = header,
            Binding = new Binding($"Profiles[{header}]"),
            Width = new DataGridLength(68),
            ElementStyle = (Style)FindResource("ResultCellText"),
        });
    }

    private void ResetProfileColumns()
    {
        while (ResultsGrid.Columns.Count > 9)
            ResultsGrid.Columns.RemoveAt(ResultsGrid.Columns.Count - 2);
        StatusColumn.Visibility = _viewModel.ResultStatusVisible
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ResultStatusVisible))
        {
            StatusColumn.Visibility = _viewModel.ResultStatusVisible
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        else if ((e.PropertyName == nameof(MainViewModel.IsBusy) ||
                  e.PropertyName == nameof(MainViewModel.IsInitializing) ||
                  e.PropertyName == nameof(MainViewModel.IsSmokeTestRunning)) &&
                 !_viewModel.IsBusy &&
                 !_viewModel.IsInitializing &&
                 !_viewModel.IsSmokeTestRunning &&
                 _closeWhenIdle)
        {
            _closeWhenIdle = false;
            Dispatcher.BeginInvoke(new Action(Close));
        }
    }

    private void LocalizeResultHeaders()
    {
        var keys = new[]
        {
            "rank",
            "core",
            "type",
            "current_co",
            "test_co",
            "measured_voltage",
            "reference_voltage",
            "voltage_delta",
            "status",
        };
        for (var index = 0; index < keys.Length; index++)
            ResultsGrid.Columns[index].Header = _viewModel.L[keys[index]];
    }

    private Task<T> OnUiThreadAsync<T>(Func<T> action)
    {
        if (Dispatcher.CheckAccess())
            return Task.FromResult(action());
        return Dispatcher.InvokeAsync(action).Task;
    }
```
