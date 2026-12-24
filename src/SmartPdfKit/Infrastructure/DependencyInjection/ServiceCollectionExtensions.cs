using System;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SmartPdfKit.Infrastructure.Ocr;
using SmartPdfKit.Infrastructure.Pdfsharp;
using SmartPdfKit.Infrastructure.Rendering;
using SmartPdfKit.Infrastructure.Text;
using SmartPdfKit.Interfaces;
using SmartPdfKit.Services;

namespace Microsoft.Extensions.DependencyInjection
{
	/// <summary>
	/// Contains extension methods for configuring SmartPdfKit dependency injection.
	/// </summary>
	public static class ServiceCollectionExtensions
	{
		/// <summary>
		/// Registers SmartPdfKit core and infrastructure services in the dependency injection container.
		/// Services that are already registered, such as a custom <see cref="IOcrProvider"/>, are kept.
		/// Logging is optional.
		/// </summary>
		/// <param name="services">The service collection.</param>
		/// <returns>The updated service collection.</returns>
		public static IServiceCollection AddSmartPdfKit(this IServiceCollection services)
		{
			if (services == null) throw new ArgumentNullException(nameof(services));

			// Register infrastructure engines
			services.TryAddSingleton<IPdfProcessor, PdfsharpProcessor>();
			services.TryAddSingleton<IPdfRenderer, PdfiumRenderer>();
			services.TryAddSingleton<IPdfTextExtractor, PdfPigTextExtractor>();
			services.TryAddSingleton<IOcrProvider, TesseractOcrProvider>();

			// Register core user-facing service
			services.TryAddSingleton<IPdfService>(provider => new PdfService(
				provider.GetRequiredService<IPdfProcessor>(),
				provider.GetRequiredService<IPdfRenderer>(),
				provider.GetRequiredService<IPdfTextExtractor>(),
				provider.GetService<ILogger<PdfService>>() ?? NullLogger<PdfService>.Instance,
				provider.GetService<IOcrProvider>()));

			return services;
		}
	}
}
