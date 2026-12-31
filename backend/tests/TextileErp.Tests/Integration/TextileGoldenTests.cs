using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using TextileErp.Application.Accounts;
using TextileErp.Application.Masters;
using TextileErp.Application.Pos;
using TextileErp.Application.Reports;
using TextileErp.Application.Trade;
using TextileErp.Domain;
using TextileErp.Infrastructure.Persistence;
using static TextileErp.Tests.Integration.ApiFixture;

namespace TextileErp.Tests.Integration;

/// <summary>A database of its own for the golden tests, so their report figures depend on nothing else.</summary>
[CollectionDefinition("golden")]
public class GoldenCollection : ICollectionFixture<ApiFixture>;

/// <summary>
/// The textile shop's day, end to end, against a saved snapshot. Written before any trading-pack code: a textile shop must see
/// exactly the same stock, costs, balances, GST and report figures after the packs arrive. When a textile figure is meant to
/// change, run once with GOLDEN_UPDATE=1 and review the snapshot's diff like code.
/// </summary>
[Collection("golden")]
public class TextileGoldenTests(ApiFixture api)
{
    /// <summary>The last migration before the trading packs: the packs' migrations go down to it and up again.</summary>
    private const string LastTextileMigration = "20261231061203_SimpleMode";

    [DbFact]
    public async Task A_full_textile_day_matches_the_snapshot_and_survives_the_trading_migrations()
    {
        var snapshot = await RunTextileDayAsync();
        CompareWithSnapshot(snapshot);

        // The trading migrations, taken down to textile and up again on a database full of textile data,
        // leave every row and total as it was.
        var before = await TableFiguresAsync();
        using (var scope = api.Scope())
        {
            var migrator = scope.ServiceProvider.GetRequiredService<AppDbContext>().GetService<IMigrator>();
            await migrator.MigrateAsync(LastTextileMigration);
            await migrator.MigrateAsync();
        }
        Assert.Equal(before, await TableFiguresAsync());
    }

    private async Task<JsonObject> RunTextileDayAsync()
    {
        var shop = await api.ShowroomAsync();
        var apparel = await api.IdAsync("tax_groups", "name", "Apparel & made-ups (value based)");
        var fabricTax = await api.IdAsync("tax_groups", "name", "GST 5% (fabrics)");

        // Items: a shirt in sizes and colours, and shirting fabric in rolls.
        var shirt = await api.PostAsync<ItemDto>("masters/items", new ItemDto(0, null, "Golden Cotton Shirt", null,
            await api.IdAsync("categories", "name", "Readymade - Men"), null, null, null, "Cotton", "6205", await api.IdAsync("uoms", "code", "PCS"), null,
            apparel, null, ItemKind.Piece, false, 2, true,
            [
                new VariantDto(0, null, null, "M", "White", 999, 899, 800, 450, true),
                new VariantDto(0, null, null, "L", "White", 999, 899, 800, 450, true),
                new VariantDto(0, null, null, "L", "Blue", 1499, 1299, 1150, 700, true),
            ], 0));
        var fabric = await api.PostAsync<ItemDto>("masters/items", new ItemDto(0, null, "Golden Shirting", null,
            await api.IdAsync("categories", "name", "Fabrics - Shirting"), null, null, null, "Cotton", "5208", await api.IdAsync("uoms", "code", "MTR"), null,
            fabricTax, null, ItemKind.Fabric, true, 20, true, [new VariantDto(0, null, null, null, "Sky", 180, 160, 140, 95, true)], 0));
        var (m, l, lBlue, cloth) = (shirt.Variants[0].Id, shirt.Variants[1].Id, shirt.Variants[2].Id, fabric.Variants[0].Id);

        var supplier = await api.PostAsync<PartyDto>("masters/parties", new PartyDto(0, null, "Golden Mills", PartyType.Supplier, null,
            null, "33", null, null, null, null, null, null, 0, 30, null, null, null, 0, true, 0));
        var customer = await api.PostAsync<PartyDto>("masters/parties", new PartyDto(0, null, "Golden Traders", PartyType.Customer, null,
            null, "33", null, null, null, null, null, null, 0, 30, null, null, null, 0, true, 0));
        var outOfState = await api.PostAsync<PartyDto>("masters/parties", new PartyDto(0, null, "Golden Bengaluru Store", PartyType.Customer, null,
            null, "29", null, null, null, null, null, null, 0, 30, null, null, null, 0, true, 0));
        var agent = await api.PostAsync<AgentDto>("masters/agents", new AgentDto(0, "Golden Agent", null, 2, true, 0));

        // Purchase: shirts in three variants, two rolls of fabric with shades.
        var purchase = await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, supplier.Id, api.Today,
            Line(m, 10, 450), Line(l, 8, 450), Line(lBlue, 6, 700),
            Line(cloth, 50, 95) with { NewLotNo = "GR-1", Shade = "A" }, Line(cloth, 40.5m, 97) with { NewLotNo = "GR-2", Shade = "B" })
            with { Reference = "GOLDEN-1", OtherCharges = 250 });
        var rolls = purchase.Lines.Where(x => x.VariantId == cloth).Select(x => x.LotId!.Value).ToArray();

        // Counter bill, prices include GST, paid by cash and UPI.
        var terminal = (await api.PostAsync<PosTerminalDto>("pos/terminals", new PosTerminalDto(0, "G1", "Golden counter", shop, null, true, 0))).Id;
        await api.PostAsync<JsonElement>("pos/shifts", new { terminalId = terminal, openingCash = 1000 });
        var counter = await api.PostAsync<TradeDocumentDto>("pos/checkout",
            Doc(DocType.SalesInvoice, shop, null, api.Today, Line(m, 2, 899), Line(cloth, 2.5m, 160) with { LotId = rolls[0] }) with
            {
                Channel = SalesChannel.Counter, TerminalId = terminal, PriceIncludesTax = true,
                Payments = [new PaymentDto(PaymentMode.Cash, 1000, null), new PaymentDto(PaymentMode.Upi, 1198, "UPI-G1")],
            });

        // Wholesale invoices: one in the state with an agent and a bill discount, one to another state (IGST).
        var wholesale = await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, customer.Id, api.Today,
            Line(l, 5, 800), Line(lBlue, 3, 1150) with { DiscountPercent = 5 }, Line(cloth, 30, 140) with { LotId = rolls[0] })
            with { AgentId = agent.Id, AgentCommissionPercent = 2, BillDiscount = 100, OtherCharges = 150 });
        var interState = await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, outOfState.Id, api.Today,
            Line(m, 4, 800), Line(cloth, 20, 140) with { LotId = rolls[1] }));

        // Sales return of part of the wholesale bill, then the customer pays by bank.
        var ret = await api.GetAsync<TradeDocumentDto>($"docs/{wholesale.Id}/convert?to=SalesReturn");
        var returned = await api.PostDocAsync(ret with { Lines = [ret.Lines[0] with { Qty = 1 }] });
        var bank = await api.IdAsync("ledger_accounts", "code", "BANK");
        await api.PostAsync<VoucherDto>("accounts/vouchers", new VoucherDto(0, VoucherType.Receipt, null, api.Today, DocStatus.Draft,
            bank, null, customer.Id, null, null, 3000, PaymentMode.Bank, "NEFT-G1", null, [], null, null, 0));

        var docs = new JsonObject();
        foreach (var (name, d) in new[] { ("purchase", purchase), ("counter", counter), ("wholesale", wholesale), ("interState", interState), ("return", returned) })
            docs[name] = JsonSerializer.SerializeToNode(new
            {
                d.GrossAmount, d.LineDiscount, d.BillDiscount, d.TaxableAmount, d.Cgst, d.Sgst, d.Igst, d.OtherCharges, d.RoundOff, d.NetAmount,
                Lines = d.Lines.Select(x => new { x.Qty, x.Rate, x.DiscountPercent, x.TaxableAmount, x.TaxRate, x.Cgst, x.Sgst, x.Igst, x.LineTotal }),
            }, Json);

        var stock = new JsonObject();
        foreach (var (name, v) in new[] { ("shirt M white", m), ("shirt L white", l), ("shirt L blue", lBlue), ("shirting", cloth) })
            stock[name] = await api.StockAsync(v);

        var parties = new JsonObject();
        foreach (var (name, id) in new[] { ("supplier", supplier.Id), ("customer", customer.Id), ("out of state", outOfState.Id) })
            parties[name] = (await api.GetAsync<JsonElement>($"docs/party-standing?partyId={id}")).GetProperty("balance").GetDecimal();

        var reports = new JsonObject();
        foreach (var key in new[] { "stock-summary", "profit-loss", "trial-balance", "day-book" })
        {
            var r = await api.GetAsync<ReportResult>($"reports/{key}");
            reports[key] = Normalise(JsonSerializer.SerializeToNode(new { r.Columns, r.Rows }, Json));
        }

        return new JsonObject { ["documents"] = docs, ["stock"] = stock, ["partyBalances"] = parties, ["reports"] = reports };
    }

    /// <summary>Row counts of every table and the totals that matter, to compare before and after the migrations.</summary>
    private async Task<string> TableFiguresAsync()
    {
        var lines = new List<string>();
        var tables = new List<string>();
        await using (var c = new Npgsql.NpgsqlConnection(api.ConnectionString))
        {
            await c.OpenAsync();
            await using var cmd = new Npgsql.NpgsqlCommand(
                "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE' AND table_name <> '__ef_migrations_history' ORDER BY 1", c);
            await using var rd = await cmd.ExecuteReaderAsync();
            while (await rd.ReadAsync()) tables.Add(rd.GetString(0));
        }
        foreach (var t in tables) lines.Add($"{t}: {await api.ScalarAsync<long>($"SELECT count(*) FROM \"{t}\"")}");
        foreach (var sum in new[]
        {
            "SELECT coalesce(sum(net_amount), 0) FROM trade_documents", "SELECT coalesce(sum(taxable_amount), 0) FROM trade_lines",
            "SELECT coalesce(sum(debit), 0) FROM ledger_entries", "SELECT coalesce(sum(credit), 0) FROM ledger_entries",
            "SELECT coalesce(sum(qty_in - qty_out), 0) FROM stock_movements", "SELECT coalesce(sum(quantity), 0) FROM stock_balances",
        })
            lines.Add($"{sum}: {await api.ScalarAsync<decimal>(sum)}");
        return string.Join("\n", lines);
    }

    // ---------------------------------------------------------------- snapshot

    private static readonly Regex DocNo = new(@"^[A-Z]{1,6}/\d{2}-\d{2}/\d+$");
    private static readonly Regex Date = new(@"^(\d{4}-\d{2}-\d{2}|\d{2}-\d{2}-\d{4})");

    /// <summary>Takes out what changes from day to day and run to run: dates, document numbers, record ids and links.</summary>
    private static JsonNode? Normalise(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var key in o.Select(p => p.Key).ToList())
                {
                    if (key == "_doc" || key.Equals("id", StringComparison.OrdinalIgnoreCase) || key.EndsWith("Id")) { o.Remove(key); continue; }
                    o[key] = Normalise(o[key]?.DeepClone());
                }
                return o;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++) a[i] = Normalise(a[i]?.DeepClone());
                return a;
            case JsonValue v when v.TryGetValue<string>(out var s):
                return DocNo.IsMatch(s) ? "<doc no>" : Date.IsMatch(s) ? "<date>" : s;
            default:
                return node;
        }
    }

    private static void CompareWithSnapshot(JsonObject actual, [CallerFilePath] string here = "")
    {
        var file = Path.Combine(Path.GetDirectoryName(here)!, "..", "Golden", "textile-day.json");
        var text = actual.ToJsonString(new JsonSerializerOptions { WriteIndented = true }).Replace("\r\n", "\n") + "\n";
        if (Environment.GetEnvironmentVariable("GOLDEN_UPDATE") == "1" || !File.Exists(file))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
            if (Environment.GetEnvironmentVariable("GOLDEN_UPDATE") != "1") Assert.Fail($"No snapshot yet: wrote {file}. Review it and run again.");
            return;
        }
        var expected = File.ReadAllText(file).Replace("\r\n", "\n");
        if (expected == text) return;
        var (e, a) = (expected.Split('\n'), text.Split('\n'));
        var first = Enumerable.Range(0, Math.Min(e.Length, a.Length)).FirstOrDefault(i => e[i] != a[i], Math.Min(e.Length, a.Length));
        Assert.Fail($"The textile day no longer matches the snapshot at line {first + 1}:\n  expected: {e.ElementAtOrDefault(first)}\n  actual:   {a.ElementAtOrDefault(first)}");
    }
}
