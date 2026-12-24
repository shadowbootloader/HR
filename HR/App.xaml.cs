using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using HR.Composition;
using HR.Data;
using HR.Pages;
using HR.Services.Assessments;
using HR.Services.Data;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HR
{
    public partial class App : Application
    {
        private IDisposable? _services;
        private IDbContextFactory<PersonnelDbContext>? _dbContextFactory;
        private IEncryptedAuditLogger? _auditLogger;
        private ILogger? _logger;
        private LoginWindow? _schemaLoginWindow;

        public IServiceProvider? Services { get; private set; }
        /// <summary>فونت پیش‌فرض همه‌ی متن‌ها: B Nazanin از منابع برنامه.</summary>
        private static void ApplyDefaultFont()
        {
            var font = new FontFamily("pack://application:,,,/Fonts/#B Nazanin");
            TextElement.FontFamilyProperty.OverrideMetadata(typeof(TextElement), new FrameworkPropertyMetadata(font));
            TextBlock.FontFamilyProperty.OverrideMetadata(typeof(TextBlock), new FrameworkPropertyMetadata(font));
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            StartupTiming.Mark("process-start");
            ApplyDefaultFont();
            var provider = AppComposition.Build();
            // تنها نقطهٔ حل factory؛ همین نمونه به LookupCache، LoginWindow و MainWindow داده می‌شود.
            _dbContextFactory = ResolveDbContextFactory(provider);
            LookupCache.UseFactory(_dbContextFactory);
            _auditLogger = provider.GetRequiredService<IEncryptedAuditLogger>();
            EncryptedAudit.Current = _auditLogger;
            _logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("HR.App");
            _services = provider;
            Services = provider;
            EncryptedAudit.Info("HR.App", "Startup", "application starting");
            _logger.LogInformation("HR application starting");
            StartupTiming.Mark("services-ready");
            WarmDatabase(_dbContextFactory);
            DatabaseSchemaCheckHost.Start(_dbContextFactory, _logger);
            DatabaseSchemaLogin.StartWatching(new SchemaLoginUi(this));
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
            ShowLogin();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            DatabaseSchemaLogin.NotifyShutdown();
            try
            {
                EncryptedAudit.Info("HR.App", "Shutdown", "application exiting");
                _logger?.LogInformation("HR application exiting");
                _auditLogger?.FlushAsync().GetAwaiter().GetResult();
            }
            catch (Exception)
            {
            }

            EncryptedAudit.Current = null;
            _auditLogger = null;
            _logger = null;
            _services?.Dispose();
            _services = null;
            _dbContextFactory = null;
            Services = null;
            base.OnExit(e);
        }

        private static IDbContextFactory<PersonnelDbContext> ResolveDbContextFactory(IServiceProvider provider)
            => provider.GetRequiredService<IDbContextFactory<PersonnelDbContext>>();

        private static void WarmDatabase(IDbContextFactory<PersonnelDbContext> factory)
        {
            _ = Task.Run(() =>
            {
                try
                {
                    using var db = factory.CreateDbContext();
                    db.Database.CanConnect();
                }
                catch (Exception)
                {
                    // پنجره ورود خطای اتصال را نشان می‌دهد.
                }
            });
        }

        private async void ShowLogin()
        {
            var factory = _dbContextFactory
                ?? throw new InvalidOperationException("کارخانه زمینه پایگاه در دسترس نیست.");
            var login = new LoginWindow(factory);
            _schemaLoginWindow = login;
            DatabaseSchemaLogin.NotifyLoginShown();
            StartupTiming.Mark("login-shown");
            bool accepted;
            try
            {
                accepted = login.ShowDialog() == true;
            }
            finally
            {
                if (ReferenceEquals(_schemaLoginWindow, login))
                    _schemaLoginWindow = null;
            }
            if (!accepted)
            {
                DatabaseSchemaLogin.NotifyShutdown();
                Shutdown();
                return;
            }

            DatabaseSchemaLogin.NotifySignedIn();
            try
            {
                // رشتهٔ UI را مسدود نمی‌کنیم؛ کاتالوگ پیش از باز شدن MainWindow آماده می‌شود.
                // ShutdownMode تا آن لحظه OnExplicitShutdown است تا نبود پنجره برنامه را نبندد.
                await AssessmentCatalogBootstrap.RunAsync(factory);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                EncryptedAudit.Failure("HR.App", "CatalogBootstrap", ex);
                MessageBox.Show(
                    ex.Message,
                    "بذر کاتالوگ آزمون",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            _ = HR.Services.Data.LookupCache.GetAsync();
            var main = new MainWindow(factory);
            MainWindow = main;
            main.Closed += (_, _) =>
            {
                if (main.LogoutRequested)
                    ShowLogin();
                else
                    Shutdown();
            };
            main.Show();
            DatabaseSchemaLogin.NotifyMainWindowShown();
            StartupTiming.Mark("main-window-shown");
        }

        private sealed class SchemaLoginUi : IDatabaseSchemaLoginUi
        {
            private readonly App _app;

            public SchemaLoginUi(App app) => _app = app;

            public Task ShowMessageAsync(string message)
                => _app.Dispatcher.InvokeAsync(() =>
                {
                    var owner = FindMessageOwner(_app);
                    if (owner != null)
                    {
                        MessageBox.Show(
                            owner,
                            message,
                            "پایگاه داده",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                    }
                    else
                    {
                        MessageBox.Show(
                            message,
                            "پایگاه داده",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                    }
                }).Task;

            private static Window? FindMessageOwner(App app)
            {
                Window? login = null;
                foreach (Window window in app.Windows)
                {
                    if (!IsShownWindow(window))
                        continue;
                    if (window.IsActive)
                        return window;
                    if (login == null && window is LoginWindow)
                        login = window;
                }

                if (IsShownWindow(app.MainWindow))
                    return app.MainWindow;
                return login;
            }

            private static bool IsShownWindow(Window? window)
                => window != null && window.IsLoaded && window.IsVisible;

            public Task CloseLoginAsync()
                => _app.Dispatcher.InvokeAsync(() =>
                {
                    if (_app._schemaLoginWindow != null)
                    {
                        _app._schemaLoginWindow.CloseForSchemaCheck();
                        return;
                    }

                    foreach (Window window in _app.Windows)
                    {
                        if (window is LoginWindow login)
                            login.CloseForSchemaCheck();
                    }
                }).Task;
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Debug.WriteLine(e.Exception);
            EncryptedAudit.Failure("HR.App", "DispatcherUnhandledException", e.Exception);
            _logger?.LogError(e.Exception, "Unhandled dispatcher exception");

            MessageBox.Show(
                e.Exception.Message,
                "خطای پیش‌بینی‌نشده",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            e.Handled = true;
        }

        private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            if (e.ExceptionObject is Exception exception)
            {
                Debug.WriteLine(exception);
                EncryptedAudit.Failure("HR.App", "AppDomainUnhandledException", exception);
                _logger?.LogCritical(exception, "Unhandled domain exception");
                try { _auditLogger?.FlushAsync().GetAwaiter().GetResult(); }
                catch (Exception) { }
            }
        }

        private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            EncryptedAudit.Failure("HR.App", "UnobservedTaskException", e.Exception);
            _logger?.LogError(e.Exception, "Unobserved task exception");
            e.SetObserved();
        }
    }
}
