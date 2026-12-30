using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Klyroo.Query.Tests;

public sealed class QueryGroupTests : BunitContext
{
    public enum CustomerStatus { Active, Suspended, Closed }

    private sealed record CustomerFilter(string Search, int Page, CustomerStatus? Status);

    private static readonly CustomerFilter DefaultFilter = new("", 1, null);
    private static readonly RendererInfo Interactive = new("Server", true);
    private static readonly RendererInfo Static = new("Static", false);

    private (NavigationManager Nav, QueryState State) Setup(string uri = "http://localhost/customers")
    {
        Services.AddKlyrooQuery();
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(uri);
        return (nav, Services.GetRequiredService<QueryState>());
    }

    private static QueryGroup<CustomerFilter> CreateCustomerGroup(
        QueryState state,
        string owner = "CustomerList",
        RendererInfo? renderer = null,
        string? prefix = "customers") =>
        state
            .Group(DefaultFilter, owner, renderer ?? Interactive, prefix)
            .Add("q", f => f.Search, (f, v) => f with { Search = v }, QueryCodecs.String)
            .Add("p", f => f.Page, (f, v) => f with { Page = v }, QueryCodecs.Int32)
            .Add("status", f => f.Status, (f, v) => f with { Status = v }, QueryCodecs.Optional(QueryCodecs.Enum<CustomerStatus>()));

    // Running writes and FlushAsync on the single-threaded renderer dispatcher keeps the scheduled FlushAfterYieldAsync from racing on a thread-pool thread.
    private Task WriteAndFlushAsync(QueryState state, Action write) =>
        Renderer.Dispatcher.InvokeAsync(() =>
        {
            write();
            return state.FlushAsync();
        });

    [Fact]
    public async Task Prefix_namespaces_keys_and_leaves_default_properties_out_of_the_URL()
    {
        var (nav, qs) = Setup();
        using var group = CreateCustomerGroup(qs, prefix: "customers");

        Assert.Equal(DefaultFilter, group.Value);

        await WriteAndFlushAsync(qs, () => Assert.True(group.Set(new CustomerFilter("alice", 2, null))));

        Assert.Equal("alice", qs.Get("customers.q"));
        Assert.Equal("2", qs.Get("customers.p"));
        Assert.Null(qs.Get("customers.status"));
        Assert.Equal("http://localhost/customers?customers.q=alice&customers.p=2", nav.Uri);

        // Resetting a property back to its default removes only that key from the URL.
        await WriteAndFlushAsync(qs, () => Assert.True(group.Update(f => f with { Page = 1 })));

        Assert.Equal("alice", qs.Get("customers.q"));
        Assert.Null(qs.Get("customers.p"));
        Assert.Equal("http://localhost/customers?customers.q=alice", nav.Uri);

        // Resetting every property to its default clears the query string completely.
        await WriteAndFlushAsync(qs, () => Assert.True(group.Set(DefaultFilter)));

        Assert.Null(qs.Get("customers.q"));
        Assert.Equal("http://localhost/customers", nav.Uri);
    }

    [Fact]
    public void Unparseable_property_reads_as_the_default()
    {
        var (_, qs) = Setup("http://localhost/customers?customers.q=alice&customers.p=abc&customers.status=unknown");
        using var group = CreateCustomerGroup(qs, prefix: "customers");

        Assert.Equal(new CustomerFilter("alice", 1, null), group.Value);
    }

    [Fact]
    public void Duplicate_key_claim_throws_naming_both_owners_and_disposing_frees_the_key()
    {
        var (_, qs) = Setup();
        var first = CreateCustomerGroup(qs, owner: "MainCustomers", renderer: Static, prefix: "customers");

        using (var second = qs.Group(DefaultFilter, "SidebarCustomers", Static, "customers"))
        {
            var error = Assert.Throws<InvalidOperationException>(() =>
                second.Add("p", f => f.Page, (f, v) => f with { Page = v }, QueryCodecs.Int32));

            Assert.Contains("customers.p", error.Message, StringComparison.Ordinal);
            Assert.Contains("MainCustomers", error.Message, StringComparison.Ordinal);
            Assert.Contains("SidebarCustomers", error.Message, StringComparison.Ordinal);
        }

        // Disposing the first group releases its keys so another group can claim them.
        first.Dispose();

        using var replacement = CreateCustomerGroup(qs, owner: "ReplacementCustomers", prefix: "customers");
        Assert.Equal(DefaultFilter, replacement.Value);
    }

    [Fact]
    public void HrefWith_writes_non_default_keys_and_preserves_other_parameters()
    {
        var (_, qs) = Setup("http://localhost/customers?utm_source=mail&customers.q=old&customers.p=2");
        using var group = CreateCustomerGroup(qs, prefix: "customers");

        var next = group.HrefWith(new CustomerFilter("alice", 1, CustomerStatus.Active));
        Assert.Equal("/customers?utm_source=mail&customers.q=alice&customers.status=Active", next);

        var cleared = group.HrefWith(DefaultFilter);
        Assert.Equal("/customers?utm_source=mail", cleared);
    }

    [Fact]
    public async Task Set_Update_and_URL_changes_notify_Changed_only_when_group_value_changes()
    {
        var (nav, qs) = Setup("http://localhost/customers?utm_source=mail");
        using var group = CreateCustomerGroup(qs, prefix: "customers");

        var notifications = new List<CustomerFilter>();
        group.Changed += () => notifications.Add(group.Value);

        // Set raises Changed once with the new record.
        await WriteAndFlushAsync(qs, () => Assert.True(group.Set(new CustomerFilter("bob", 1, CustomerStatus.Suspended))));
        Assert.Single(notifications);
        Assert.Equal(new CustomerFilter("bob", 1, CustomerStatus.Suspended), notifications[0]);

        // Writing the exact same record does not raise Changed again.
        await WriteAndFlushAsync(qs, () => Assert.True(group.Set(new CustomerFilter("bob", 1, CustomerStatus.Suspended))));
        Assert.Single(notifications);

        // Update transforms the current record and raises Changed.
        await WriteAndFlushAsync(qs, () => Assert.True(group.Update(f => f with { Page = f.Page + 2 }, QueryHistory.Push)));
        Assert.Equal(2, notifications.Count);
        Assert.Equal(new CustomerFilter("bob", 3, CustomerStatus.Suspended), notifications[1]);

        // Changing an unrelated parameter does not notify the group.
        nav.NavigateTo("http://localhost/customers?utm_source=newsletter&customers.q=bob&customers.p=3&customers.status=Suspended");
        Assert.Equal(2, notifications.Count);

        // An external navigation that changes a group key notifies Changed with the parsed record.
        nav.NavigateTo("http://localhost/customers?utm_source=newsletter&customers.q=carol&customers.p=5");
        Assert.Equal(3, notifications.Count);
        Assert.Equal(new CustomerFilter("carol", 5, null), notifications[2]);
    }

    [Fact]
    public void Non_interactive_renderer_reads_and_builds_HrefWith_without_writing()
    {
        var (nav, qs) = Setup("http://localhost/customers?customers.q=alice&customers.p=2");
        using var group = CreateCustomerGroup(qs, renderer: Static, prefix: "customers");

        Assert.Equal(new CustomerFilter("alice", 2, null), group.Value);
        Assert.False(group.Set(new CustomerFilter("bob", 3, null)));
        Assert.False(group.Update(f => f with { Page = 4 }));
        Assert.Equal("http://localhost/customers?customers.q=alice&customers.p=2", nav.Uri);
        Assert.Equal("/customers?customers.q=alice&customers.p=3", group.HrefWith(group.Value with { Page = 3 }));
    }
}
