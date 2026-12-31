using System.Net.Http.Json;
using System.Text.Json;
using TextileErp.Application.Auth;
using TextileErp.Application.Masters;
using TextileErp.Application.Pos;
using TextileErp.Application.Setup;
using TextileErp.Application.Trade;
using TextileErp.Domain;
using static TextileErp.Tests.Integration.ApiFixture;

namespace TextileErp.Tests.Integration;

/// <summary>The simpler app: the short item form, simple mode, the counter's best-seller tiles and the demo sign-in.</summary>
[Collection("api")]
public class SimplerAppTests(ApiFixture api)
{
    private async Task<long> NewCategoryAsync() =>
        (await api.PostAsync<CategoryDto>("masters/categories", new CategoryDto(0, api.Unique("Cat "), null, null, true, 0))).Id;

    /// <summary>What the short form sends: no item code, no HSN code, no unit.</summary>
    private async Task<ItemDto> ShortFormItemAsync(long category, ItemKind kind = ItemKind.Piece) =>
        await api.PostAsync<ItemDto>("masters/items", new ItemDto(0, null, api.Unique("Short form "), null, category, null, null, null, null, "",
            0, null, await api.IdAsync("tax_groups", "name", "Apparel & made-ups (value based)"), null, kind, false, 0, true,
            [new VariantDto(0, null, null, "M", null, 0, 799, 700, 450, true)], 0));

    [DbFact]
    public async Task An_item_saved_without_code_HSN_or_unit_takes_them_from_its_category()
    {
        var category = await NewCategoryAsync();
        var first = await api.PostAsync<ItemDto>("masters/items", new ItemDto(0, null, api.Unique("Kurta "), null, category, null, null, null, null, "6205",
            await api.IdAsync("uoms", "code", "PCS"), null, await api.IdAsync("tax_groups", "name", "Apparel & made-ups (value based)"), null,
            ItemKind.Piece, false, 0, true, [new VariantDto(0, null, null, null, null, 0, 899, 800, 500, true)], 0));

        var quick = await ShortFormItemAsync(category);
        Assert.StartsWith("IT", quick.Code);
        Assert.Equal("6205", quick.HsnCode);
        Assert.Equal(first.UomId, quick.UomId);

        // Fabric in a category with no fabric yet: metres.
        var fabric = await ShortFormItemAsync(category, ItemKind.Fabric);
        Assert.Equal("MTR", fabric.UomCode);

        // A category with nothing in it yet has no HSN to give: the form says where to type it.
        var empty = await NewCategoryAsync();
        var refused = await api.PostRefusedAsync("masters/items", new ItemDto(0, null, api.Unique("No HSN "), null, empty, null, null, null, null, "",
            0, null, first.TaxGroupId, null, ItemKind.Piece, false, 0, true, [new VariantDto(0, null, null, null, null, 0, 100, 90, 60, true)], 0));
        Assert.Contains("HSN", refused);
    }

    [DbFact]
    public async Task A_shop_starts_in_simple_mode_and_the_owner_can_turn_it_off()
    {
        var company = await api.GetAsync<CompanyDto>("admin/company");
        Assert.True(company.SimpleMode);
        try
        {
            var r = await api.Client.PutAsJsonAsync("admin/company", company with { SimpleMode = false }, Json);
            Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
            Assert.False((await api.GetAsync<CompanyDto>("admin/company")).SimpleMode);
        }
        finally
        {
            await api.Client.PutAsJsonAsync("admin/company", company with { SimpleMode = true }, Json);
        }
    }

    [DbFact]
    public async Task The_best_seller_tiles_show_what_this_counter_sold_on_most_bills()
    {
        // A location and counter of their own, so other tests' bills don't change the order.
        var branch = await api.ScalarAsync<long>("SELECT id FROM branches ORDER BY id LIMIT 1");
        var place = (await api.PostAsync<LocationDto>("masters/locations",
            new LocationDto(0, branch, null, "T" + api.Unique("")[..7], api.Unique("Tiles "), LocationType.Showroom, true, 0))).Id;
        var terminal = (await api.PostAsync<PosTerminalDto>("pos/terminals", new PosTerminalDto(0, "B" + api.Unique("")[..6], api.Unique("Tiles counter "), place, null, true, 0))).Id;
        await api.PostAsync<JsonElement>("pos/shifts", new { terminalId = terminal, openingCash = 0 });

        Assert.Empty(await api.GetAsync<List<VariantInfo>>($"pos/best-sellers?locationId={place}"));

        var saree = await api.CreateItemAsync("GST 5% (fabrics)", 600, 1000);
        var dhoti = await api.CreateItemAsync("GST 5% (fabrics)", 200, 400);
        var supplier = (await api.CreatePartyAsync(PartyType.Supplier, "33")).Id;
        await api.PostDocAsync(Doc(DocType.PurchaseInvoice, place, supplier, api.Today, Line(saree.Variants[0].Id, 10, 600), Line(dhoti.Variants[0].Id, 10, 200)));

        Task<TradeDocumentDto> Bill(ItemDto item, int pieces, decimal rate) => api.PostAsync<TradeDocumentDto>("pos/checkout",
            Doc(DocType.SalesInvoice, place, null, api.Today, Line(item.Variants[0].Id, pieces, rate)) with
            {
                Channel = SalesChannel.Counter, TerminalId = terminal, PriceIncludesTax = true, Payments = [new PaymentDto(PaymentMode.Cash, pieces * rate, null)],
            });
        // The dhoti went on two bills, the saree on one bill of three pieces: bills count, not pieces.
        await Bill(dhoti, 1, 400);
        await Bill(dhoti, 1, 400);
        await Bill(saree, 3, 1000);

        var tiles = await api.GetAsync<List<VariantInfo>>($"pos/best-sellers?locationId={place}");
        Assert.Equal([dhoti.Variants[0].Id, saree.Variants[0].Id], tiles.Select(t => t.VariantId));
        Assert.Equal([8m, 7m], tiles.Select(t => t.Stock ?? -1));
    }

    [DbFact]
    public async Task A_real_shop_has_no_demo_sign_in_and_the_login_screen_says_so()
    {
        var status = await api.GetAsync<LoginStatus>("auth/status", api.NewClient());
        Assert.False(status.Demo);
        Assert.Equal(0L, await api.ScalarAsync<long>("SELECT count(*) FROM users WHERE username = $1", DemoLogin.Username));
    }
}

/// <summary>The demo sign-in is protected only in the demo shop, and only that one user.</summary>
public class DemoLoginRuleTests
{
    [Fact]
    public void Only_the_demo_user_in_the_demo_shop_is_protected()
    {
        Assert.True(new DemoLogin(true).IsProtected(new User { Username = DemoLogin.Username }));
        Assert.False(new DemoLogin(true).IsProtected(new User { Username = "admin" }));
        // On a real shop a user who happens to be called "demo" is an ordinary user.
        Assert.False(new DemoLogin(false).IsProtected(new User { Username = DemoLogin.Username }));
        Assert.Throws<DomainException>(() => new DemoLogin(true).RefuseChange(new User { Username = DemoLogin.Username }));
    }
}
