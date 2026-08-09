# `src/CurveAlign.App/Views/MainWindow.xaml`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```xml
<Button x:Name="CompactResultApplicationButton"
                  MinWidth="112" Height="40" Margin="0,0,8,0"
                  Content="{Binding L[application_open]}"
                  Style="{StaticResource DangerButton}"
                  Command="{Binding OpenResultApplicationCommand}" />

<Button x:Name="CompactViewButton"
                    Margin="14,0,8,5"
                    Content="{Binding L[compact_view]}"
                    Click="ToggleDetails_Click" />
```
