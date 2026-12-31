using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.Logging.Abstractions;

namespace ActualLab.Fusion.Tests.Blazor;

#pragma warning disable BL0006

public sealed class TestRenderer(IServiceProvider services) : Renderer(services, NullLoggerFactory.Instance)
{
    public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
    public ConcurrentQueue<Exception> Errors { get; } = new();

    public Task<TComponent> Render<TComponent>(IReadOnlyDictionary<string, object?>? parameters = null)
        where TComponent : IComponent
        => Dispatcher.InvokeAsync(async () => {
            // ComputedStateComponent can't be a root component: its first render must be a part of the parent's one
            var component = default(TComponent);
            var root = new Root(builder => {
                builder.OpenComponent(0, typeof(TComponent));
                foreach (var (name, value) in parameters ?? ImmutableDictionary<string, object?>.Empty)
                    builder.AddAttribute(1, name, value);
                builder.AddComponentReferenceCapture(2, x => component = (TComponent)x);
                builder.CloseComponent();
            });
            await RenderRootComponentAsync(AssignRootComponentId(root));
            return component!;
        });

    public Task SetParameters(IComponent component, IReadOnlyDictionary<string, object?>? parameters = null)
        => Dispatcher.InvokeAsync(() => component.SetParametersAsync(ToParameterView(parameters)));

    // Protected methods

    protected override void HandleException(Exception exception)
        => Errors.Enqueue(exception);

    protected override Task UpdateDisplayAsync(in RenderBatch renderBatch)
        => Task.CompletedTask;

    // Private methods

    private static ParameterView ToParameterView(IReadOnlyDictionary<string, object?>? parameters)
        => parameters is null
            ? ParameterView.Empty
            : ParameterView.FromDictionary(parameters.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal));

    // Nested types

    private sealed class Root(RenderFragment content) : IComponent
    {
        private RenderHandle _renderHandle;

        public void Attach(RenderHandle renderHandle)
            => _renderHandle = renderHandle;

        public Task SetParametersAsync(ParameterView parameters)
        {
            _renderHandle.Render(content);
            return Task.CompletedTask;
        }
    }
}
