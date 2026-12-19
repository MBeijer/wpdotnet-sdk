using System;

namespace PeachPied.WordPress.AspNetCore.Internal;

static class ServiceProviderExtensions
{
	extension(IServiceProvider services)
	{
		/// <summary>
		/// Gets the service object of the specified type.
		/// </summary>
		public T GetService<T>() where T : class => services?.GetService(typeof(T)) as T;

		/// <summary>
		/// Gets the service object of the specified type.
		/// </summary>
		public bool TryGetService<T>(out T service) where T : class
		{
			service = services?.GetService(typeof(T)) as T;
			return service != null;
		}
	}
}