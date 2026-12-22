using System;
using System.Diagnostics;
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

namespace HR
{
    public partial class App : Application
    {
        private IDisposable? _services;
        private IDbContextFactory<PersonnelDbContext>? _dbContextFactory;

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
            ApplyDefaultFont();
            AppLog.Info("app.start", "سامانه منابع انسانی راه‌اندازی شد.");
            var provider = AppComposition.Build();
            // تنها نقطهٔ حل factory؛ همین نمونه به LookupCache، LoginWindow و MainWindow داده می‌شود.
            _dbContextFactory = ResolveDbContextFactory(provider);
            LookupCache.UseFactory(_dbContextFactory);
            _services = provider;
            Services = provider;
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
            ShowLogin();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            AppLog.Info("app.exit", "سامانه منابع انسانی بسته شد.");
            _services?.Dispose();
            _services = null;
            _dbContextFactory = null;
            Services = null;
            base.OnExit(e);
        }

        private static IDbContextFactory<PersonnelDbContext> ResolveDbContextFactory(IServiceProvider provider)
            => provider.GetRequiredService<IDbContextFactory<PersonnelDbContext>>();

        private void ShowLogin()
        {
            var factory = _dbContextFactory
                ?? throw new InvalidOperationException("کارخانه زمینه پایگاه در دسترس نیست.");
            var login = new LoginWindow(factory);
            var accepted = login.ShowDialog() == true;
            if (!accepted)
            {
                Shutdown();
                return;
            }

            try
            {
                AssessmentCatalogBootstrap.RunAsync(factory).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                MessageBox.Show(
                    ex.Message,
                    "بذر کاتالوگ آزمون",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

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
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Debug.WriteLine(e.Exception);
            AppLog.Error("app.dispatcher", "خطای پیش‌بینی‌نشده در رابط کاربری.", e.Exception);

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
                AppLog.Error("app.domain", "خطای پیش‌بینی‌نشده در فرآیند.", exception);
            }
        }
    }
}