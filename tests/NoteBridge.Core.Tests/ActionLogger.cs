using Microsoft.Extensions.Logging;

namespace NoteBridge.Core.Tests;

/// <summary>ログを書くときに処理を呼ぶ (同期の途中の決まった所で、フォルダーを動かしたり、進んだことを確かめたりするため)</summary>
internal sealed class ActionLogger(Action<string> onLog) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        onLog(formatter(state, exception));
}
