using System.Collections.Concurrent;
using Mailboat.Rendering;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Mailboat;

/// <summary>Renders an email: its markup with the CSS inlined, its subject and its plain text.</summary>
public interface IEmailRenderer
{
    /// <param name="email">A template with its model: <c>Welcome.For(model)</c>.</param>
    /// <param name="theme">Values for the stylesheets' variables in this email alone, over the options'.</param>
    Task<RenderedEmail> RenderAsync(Email email, IReadOnlyDictionary<string, string>? theme = null, CancellationToken cancellationToken = default);
}

/// <summary>The renderer. Holds no state of an email, so one serves the process.</summary>
public sealed class EmailRenderer : IEmailRenderer
{
    private readonly MailboatOptions _options;
    private readonly IServiceProvider? _services;

    /// <summary>A renderer without a container: a template that injects a service can't render on it.</summary>
    public EmailRenderer(MailboatOptions? options = null) : this(options ?? new(), services: null)
    {
    }

    internal EmailRenderer(MailboatOptions options, IServiceProvider? services)
    {
        if (options.BaseUrl is { } url && !(url.IsAbsoluteUri && url.Scheme is "https" or "http"))
        {
            throw new ArgumentException($"MailboatOptions.BaseUrl is '{url}', which isn't an absolute http(s) URL. Fix: BaseUrl = new Uri(\"https://<your-app>/\").", nameof(options));
        }
        (_options, _services) = (options, services);
    }

    public async Task<RenderedEmail> RenderAsync(Email email, IReadOnlyDictionary<string, string>? theme = null, CancellationToken cancellationToken = default) =>
        (await InspectAsync(email, theme, cancellationToken).ConfigureAwait(false)).Email;

    /// <summary>The email, and what a send wouldn't refuse but its sender should hear of.</summary>
    internal async Task<InspectedEmail> InspectAsync(Email email, IReadOnlyDictionary<string, string>? theme = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(email);
        cancellationToken.ThrowIfCancellationRequested();
        if (_services is null)
        {
            return await RenderAsync(email, theme, null, cancellationToken).ConfigureAwait(false);
        }
        // A scope a render, so a template's scoped service is its own.
        var scope = _services.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            return await RenderAsync(email, theme, scope.ServiceProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<InspectedEmail> RenderAsync(Email email, IReadOnlyDictionary<string, string>? theme, IServiceProvider? scoped, CancellationToken cancellationToken)
    {
        var activator = new RecordingActivator(scoped, email.Template);
        var services = new RenderServices(scoped, activator);
        var logging = scoped?.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance;
        // One a render: it keeps every root until it's disposed.
        var renderer = new HtmlRenderer(services, logging);
        await using (renderer.ConfigureAwait(false))
        {
            var (html, subject) = await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>(StringComparer.Ordinal) { ["Model"] = email.Model });
                var root = await renderer.RenderComponentAsync(email.Template, parameters).ConfigureAwait(true);
                return (root.ToHtmlString(), activator.Root!.Subject);
            }).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return EmailPipeline.Run(email.Template.Name, subject, html, Stylesheet.For(email.Template, activator.Activated), _options.With(theme));
        }
    }

    /// <summary>
    /// Creates each component as Blazor would, and says which: a component's stylesheet applies to an email that created one,
    /// even one a later render of the same email took away.
    /// </summary>
    private sealed class RecordingActivator(IServiceProvider? services, Type template) : IComponentActivator
    {
        private readonly ConcurrentDictionary<Type, bool> _activated = new();
        private readonly IComponentActivator? _inner = services?.GetService<IComponentActivator>();

        public ICollection<Type> Activated => _activated.Keys;

        public IEmailTemplate? Root { get; private set; }

        public IComponent CreateInstance(Type componentType)
        {
            _activated.TryAdd(componentType, true);
            var component = _inner?.CreateInstance(componentType)
                ?? (services is null ? (IComponent)Activator.CreateInstance(componentType)! : (IComponent)ActivatorUtilities.CreateInstance(services, componentType));
            if (Root is null && componentType == template)
            {
                Root = (IEmailTemplate)component;
            }
            return component;
        }
    }

    private sealed class RenderServices(IServiceProvider? inner, IComponentActivator activator) : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(IComponentActivator) ? activator : inner?.GetService(serviceType);
    }
}

/// <summary>Mailboat in an app's container.</summary>
public static class MailboatServiceCollectionExtensions
{
    /// <summary>Registers <see cref="IEmailRenderer"/>: <c>services.AddMailboat(o => o.BaseUrl = new Uri("https://app.example/"))</c>.</summary>
    public static IServiceCollection AddMailboat(this IServiceCollection services, Action<MailboatOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var options = new MailboatOptions();
        configure?.Invoke(options);
        return services.AddSingleton<IEmailRenderer>(provider => new EmailRenderer(options, provider));
    }
}
