using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace PeachPied.WordPress.AspNetCore.Internal;

internal static class DiagnosticExtensions
{
	private static readonly string InformationalVersion = typeof(DiagnosticExtensions).GetTypeInfo().Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
	private static readonly string _logger              = "Peachpie.Compiler.Diagnostics";
	private static readonly string _loggerType          = "Observer";
	private static readonly string _module              = "WpDotNet";

	[DebuggerNonUserCode]
	private class Middleware
	{
		private readonly RequestDelegate   _next;
		private readonly IObserver<object> _observer;

		public Middleware(RequestDelegate next, IObserver<object> observer)
		{
			_next     = next;
			_observer = observer;

			_observer.OnNext("wpdotnet/started");
		}

		[DebuggerNonUserCode]
		public async Task Invoke(HttpContext context)
		{
			try
			{
				await _next.Invoke(context);
			}
			catch (Exception ex)
			{
				_observer.OnError(ex);
				throw;
			}
		}
	}

	private static bool TryInitialize(out IObserver<object> observer)
	{
		observer = null;

		try
		{
			if (Assembly.Load(_logger) is {} ass)
			{
				var t = ass.GetType(_logger + "." + _loggerType, throwOnError: false);
				if (t != null)
				{
					observer = Activator.CreateInstance(t, InformationalVersion, _module) as IObserver<object>;
				}
			}
		}
		catch
		{

		}

		return observer != null;
	}

	public static IApplicationBuilder UseDiagnostic(this IApplicationBuilder app) =>
		TryInitialize(out var observer)
			? app.UseMiddleware<Middleware>(observer)
			: app;
}