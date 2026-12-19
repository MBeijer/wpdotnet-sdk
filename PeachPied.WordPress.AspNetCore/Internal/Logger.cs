using System;
using Microsoft.Extensions.Logging;
using PeachPied.WordPress.Standard;

namespace PeachPied.WordPress.AspNetCore.Internal;

/// <summary>
/// Implementation of <see cref="IWpPluginLogger"/> passing log message to <see cref="ILogger"/>.
/// </summary>
internal sealed class Logger(ILoggerFactory logger) : IWpPluginLogger
{
	private ILogger UnderlyingLogger { get; } = logger.CreateLogger("WordPress");

	private static LogLevel AsLogLevel(IWpPluginLogger.Severity severity) => severity switch
	{
		IWpPluginLogger.Severity.Message => LogLevel.Information,
		IWpPluginLogger.Severity.Warning => LogLevel.Warning,
		IWpPluginLogger.Severity.Error   => LogLevel.Error,
		_                                => LogLevel.Trace,
	};

	public void Log(IWpPluginLogger.Severity severity, string message, Exception exception = null)
		=> UnderlyingLogger?.Log(AsLogLevel(severity), message);
}