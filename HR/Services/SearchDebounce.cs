using System;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace HR.Services
{
    /// <summary>
    /// تأخیر کوتاه برای جستجوی متنی تا هر کلید پایگاه یا درخت بصری را دوباره نسازد.
    /// نتیجه نهایی همان فیلتر قبلی است.
    /// </summary>
    internal sealed class SearchDebounce
    {
        private readonly DispatcherTimer _timer;
        private Func<Task>? _pending;

        public SearchDebounce(int milliseconds = 250)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            _timer.Tick += OnTick;
        }

        public void Schedule(Func<Task> action)
        {
            _pending = action ?? throw new ArgumentNullException(nameof(action));
            _timer.Stop();
            _timer.Start();
        }

        public void Schedule(Action action)
            => Schedule(() =>
            {
                action();
                return Task.CompletedTask;
            });

        private async void OnTick(object? sender, EventArgs e)
        {
            _timer.Stop();
            var action = _pending;
            _pending = null;
            if (action != null)
                await action();
        }
    }
}
