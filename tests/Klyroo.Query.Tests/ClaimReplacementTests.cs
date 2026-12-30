using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Klyroo.Query.Tests;

/// <summary>Blazor creates the component that replaces another one before it disposes the old one: that is not a conflict. Two components that stay are.</summary>
public sealed class ClaimReplacementTests : BunitContext
{
    private static readonly RendererInfo Interactive = new("Server", true);

    /// <summary>Claims a prefix the way the guide shows it.</summary>
    private sealed class Claimer : ComponentBase, IDisposable
    {
        private QueryClaim? _claim;

        [Inject] public QueryState Query { get; set; } = default!;

        [Parameter] public string Prefix { get; set; } = "list";

        [Parameter] public string Name { get; set; } = "";

        [Parameter] public Action<Exception>? OnConflict { get; set; }

        protected override void OnInitialized()
        {
            Query.UseRenderer(RendererInfo);
            _claim = Query.Claim(Prefix, Name);
        }

        protected override void OnAfterRender(bool firstRender)
        {
            if (firstRender && Record.Exception(() => _claim?.CheckAfterRender()) is { } conflict) OnConflict?.Invoke(conflict);
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder) => builder.AddContent(0, Name);

        public void Dispose() => _claim?.Dispose();
    }

    /// <summary>One <see cref="Claimer"/> per name, each with its name as <c>@key</c>.</summary>
    private sealed class Host : ComponentBase
    {
        [Parameter] public string[] Names { get; set; } = [];

        [Parameter] public Action<Exception>? OnConflict { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            foreach (var name in Names)
            {
                builder.OpenComponent<Claimer>(0);
                builder.SetKey(name);
                builder.AddComponentParameter(1, nameof(Claimer.Name), name);
                builder.AddComponentParameter(2, nameof(Claimer.OnConflict), OnConflict);
                builder.CloseComponent();
            }
        }
    }

    private readonly List<Exception> _conflicts = [];

    public ClaimReplacementTests() => Services.AddKlyrooQuery();

    private IRenderedComponent<Host> RenderHost(params string[] names) =>
        Render<Host>(p => p.Add(x => x.Names, names).Add(x => x.OnConflict, _conflicts.Add));

    // Runs after everything the renderer had queued, the checks of the claims included.
    private async Task SettleAsync()
    {
        for (var i = 0; i < 3; i++) await Renderer.Dispatcher.InvokeAsync(async () => await Task.Yield());
    }

    [Fact]
    public async Task A_component_with_a_new_key_takes_the_prefix_over()
    {
        SetRendererInfo(Interactive);
        var cut = RenderHost("a");
        foreach (var next in new[] { "b", "c", "d" })
        {
            cut.Render(p => p.Add(x => x.Names, [next]));
            Assert.Equal(next, cut.Markup);
            await SettleAsync();
        }
        Assert.Empty(_conflicts);

        // The last one still owns the prefix.
        cut.Render(p => p.Add(x => x.Names, ["d", "e"]));
        await SettleAsync();
        Assert.Contains("'list' of the query string is already claimed by 'd', and 'e'", Assert.Single(_conflicts).Message);
    }

    [Fact]
    public void Two_components_of_one_static_render_throw_at_once()
    {
        SetRendererInfo(new RendererInfo("Static", false));
        var error = Assert.Throws<InvalidOperationException>(() => RenderHost("a", "b"));
        Assert.Contains("already claimed by 'a', and 'b'", error.Message);
    }

    [Fact]
    public void Two_components_of_one_interactive_render_are_reported_right_after_it()
    {
        SetRendererInfo(Interactive);
        RenderHost("a", "b");
        Assert.Contains("already claimed by 'a', and 'b'", Assert.Single(_conflicts).Message);
    }

    [Fact]
    public async Task A_second_component_added_later_is_reported_after_its_render()
    {
        SetRendererInfo(Interactive);
        var cut = RenderHost("a");
        cut.Render(p => p.Add(x => x.Names, ["a", "b"]));
        await SettleAsync();
        Assert.Contains("already claimed by 'a', and 'b'", Assert.Single(_conflicts).Message);
    }

    [Fact]
    public async Task A_static_render_throws_at_once_for_a_second_component_added_later()
    {
        SetRendererInfo(new RendererInfo("Static", false));
        var cut = RenderHost("a");
        // bUnit throws the error from Render when it is already there, and hands it to the renderer otherwise.
        var error = Record.Exception(() => cut.Render(p => p.Add(x => x.Names, ["a", "b"])))
            ?? await Renderer.UnhandledException.WaitAsync(TimeSpan.FromSeconds(5), Xunit.TestContext.Current.CancellationToken);
        Assert.Contains("already claimed by 'a', and 'b'", error.Message);
        Assert.Empty(_conflicts);
    }

    [Fact]
    public async Task A_group_of_a_replaced_component_is_taken_over_and_one_that_stays_is_reported()
    {
        SetRendererInfo(Interactive);
        var state = Services.GetRequiredService<QueryState>();
        QueryGroup<Page> Create(string owner) =>
            state.Group(new Page(1), owner, Interactive, "list").Add("p", x => x.Number, (x, v) => x with { Number = v }, QueryCodecs.Int32);

        var first = await Renderer.Dispatcher.InvokeAsync(() => Create("first"));
        await SettleAsync();
        var second = await Renderer.Dispatcher.InvokeAsync(() =>
        {
            var created = Create("second");
            first.Dispose();
            return created;
        });
        await SettleAsync();
        Assert.Equal(1, second.Value.Number);

        var notified = 0;
        var third = await Renderer.Dispatcher.InvokeAsync(() =>
        {
            var created = Create("third");
            created.Changed += () => notified++;
            return created;
        });
        await SettleAsync();
        // The component renders again, and that is when it reads the group.
        Assert.Equal(1, notified);
        Assert.Contains("used by 'second' and by 'third'", Assert.Throws<InvalidOperationException>(() => third.Value).Message);
    }

    private sealed record Page(int Number);
}
