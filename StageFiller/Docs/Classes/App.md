# App

Точка входа WPF-приложения. `App.xaml` — ресурсы; `App.xaml.cs` — пустой partial (вся логика в XAML/MainWindow).

- Файл: `StageFiller/App.xaml.cs`
- База: `System.Windows.Application`
- DI: нет. `MainWindow` создаётся напрямую в XAML (`StartupUri` или `Application.Startup`).
