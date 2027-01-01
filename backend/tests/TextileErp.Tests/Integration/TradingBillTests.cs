using System.Text.Json;
using System.Net.Http.Json;
using TextileErp.Application.Accounts;
using TextileErp.Application.Masters;
using TextileErp.Application.Reports;
using TextileErp.Application.Trade;
using TextileErp.Domain;
using static TextileErp.Tests.Integration.ApiFixture;

namespace TextileErp.Tests.Integration;

/// <summary>Goods sold by weight: pieces on the line, Coolie and Freight, and the estimate that becomes a GST invoice.</summary>
[Collection("api")]
public class TradingBillTests(ApiFixture api)
{
    [DbFact]
    public async Task A_kg_bill_keeps_pieces_and_adds_coolie_and_freight()
    {
        var plate = await api.CreateItemAsync("GST 18%", purchase: 70, sale: 80, uom: "KG");
        var v = plate.Variants[0].Id;
        var shop = await api.ShowroomAsync();
        await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, (await api.CreatePartyAsync(PartyType.Supplier, "33")).Id, api.Today,
            Line(v, 1000.5m, 70) with { Pieces = 14 }));
        Assert.Equal(1000.5m, await api.StockAsync(v));

        var sale = await api.PostDocAsync(Doc(DocType.SalesInvoice, shop, (await api.CreatePartyAsync(PartyType.Customer, "33")).Id, api.Today,
            Line(v, 296.8m, 80.12m) with { Pieces = 4 }) with { Coolie = 200, Freight = 500 });
        Assert.Equal(4m, sale.Lines[0].Pieces);
        Assert.Equal((200m, 500m, 700m), (sale.Coolie, sale.Freight, sale.OtherCharges));
        Assert.Equal(23779.62m, sale.TaxableAmount);                       // 296.8 kg × 80.12
        Assert.Equal(Math.Round(23779.62m * 1.18m + 700, 0), sale.NetAmount);
        Assert.Equal(703.7m, await api.StockAsync(v));
        Assert.Equal(0, await api.LedgerDifferenceAsync(sale));
    }

    [DbFact]
    public async Task An_estimate_moves_stock_without_gst_and_becomes_one_gst_invoice()
    {
        var plate = await api.CreateItemAsync("GST 18%", purchase: 70, sale: 80, uom: "KG");
        var v = plate.Variants[0].Id;
        var shop = await api.ShowroomAsync();
        var customer = await api.CreatePartyAsync(PartyType.Customer, "33");
        await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, (await api.CreatePartyAsync(PartyType.Supplier, "33")).Id, api.Today, Line(v, 500, 70)));

        var est = await api.PostDocAsync(Doc(DocType.Estimate, shop, customer.Id, api.Today, Line(v, 100, 80) with { Pieces = 2 }) with { Coolie = 150 });
        Assert.StartsWith("EST/", est.DocNo);
        Assert.Equal((0m, 0m, 0m), (est.Cgst, est.Sgst, est.Igst));
        Assert.Equal(8150m, est.NetAmount);
        Assert.Equal(400m, await api.StockAsync(v));
        Assert.Equal(8150m, await BalanceAsync(customer.Id));
        Assert.Equal(0, await api.LedgerDifferenceAsync(est));

        // Turned into a GST invoice: the estimate is closed, the goods leave once and the customer owes the invoice only.
        var draft = await api.GetAsync<TradeDocumentDto>($"docs/{est.Id}/convert?to=SalesInvoice");
        Assert.Equal((2m, 150m), (draft.Lines[0].Pieces, draft.Coolie));
        var si = await api.PostDocAsync(draft);
        Assert.Equal(1440m, si.Cgst + si.Sgst);                            // 18% of 8,000
        Assert.Equal(9590m, si.NetAmount);
        Assert.Equal(400m, await api.StockAsync(v));
        Assert.Equal(9590m, await BalanceAsync(customer.Id));
        var closed = await api.GetAsync<TradeDocumentDto>($"docs/{est.Id}");
        Assert.Equal(DocStatus.Cancelled, closed.Status);
        Assert.Contains(si.DocNo!, closed.CancelReason);

        // Cancelling the invoice brings the goods back and clears what the customer owes.
        await api.PostAsync<TradeDocumentDto>($"docs/{si.Id}/cancel", new { reason = "Test" });
        Assert.Equal(500m, await api.StockAsync(v));
        Assert.Equal(0m, await BalanceAsync(customer.Id));
    }

    [DbFact]
    public async Task The_supplier_summary_adds_up_kg_value_and_what_is_owed()
    {
        var shop = await api.ShowroomAsync();
        var supplier = await api.CreatePartyAsync(PartyType.Supplier, "33");
        var two = await api.CreateItemAsync("GST 18%", purchase: 70, sale: 80, uom: "KG");
        var rod = await api.CreateItemAsync("GST 18%", purchase: 76, sale: 86, uom: "KG");
        var pi = await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, supplier.Id, api.Today,
            Line(two.Variants[0].Id, 500, 70) with { Pieces = 14 }, Line(rod.Variants[0].Id, 500, 76)));

        var r = await api.GetAsync<ReportResult>($"reports/supplier-summary?partyId={supplier.Id}&uom=KG");
        var total = r.Rows.Single(x => Equals(x["item"]?.ToString(), "Total"));
        Assert.Equal(1000m, ((JsonElement)total["qty"]!).GetDecimal());
        Assert.Equal(14m, ((JsonElement)total["pieces"]!).GetDecimal());
        Assert.Equal(73000m, ((JsonElement)total["value"]!).GetDecimal());       // 500 × 70 + 500 × 76
        Assert.Equal(pi.NetAmount, ((JsonElement)total["owed"]!).GetDecimal());
    }

    [DbFact]
    public async Task Walk_in_estimate_with_a_service_charge_pieces_in_stock_drawings_and_todays_rates()
    {
        var shop = await api.ShowroomAsync();
        var walkIn = await api.IdAsync("parties", "code", "WALKIN");
        var plate = await api.CreateItemAsync("GST 18%", purchase: 70, sale: 80, uom: "KG");
        var cutting = await api.CreateItemAsync("GST 18%", purchase: 0, sale: 150, kind: ItemKind.Service, uom: "PCS");
        var v = plate.Variants[0].Id;
        await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, (await api.CreatePartyAsync(PartyType.Supplier, "33")).Id, api.Today,
            Line(v, 500, 70) with { Pieces = 14 }));

        // A walk-in's estimate with a cutting charge: the charge moves no stock.
        var est = await api.PostDocAsync(Doc(DocType.Estimate, shop, walkIn, api.Today, Line(v, 140, 80) with { Pieces = 4 }, Line(cutting.Variants[0].Id, 2, 150)));
        Assert.Equal(11500m, est.NetAmount);                                  // 140 × 80 + 2 × 150
        Assert.Equal(360m, await api.StockAsync(v));
        Assert.Equal(0m, await api.StockAsync(cutting.Variants[0].Id));

        var summary = await api.GetAsync<ReportResult>("reports/stock-summary");
        var row = summary.Rows.Single(r => r["item"]!.ToString()!.StartsWith(plate.Name));
        Assert.Equal(10m, ((JsonElement)row["pcs"]!).GetDecimal());           // 14 bought, 4 sold
        Assert.DoesNotContain(summary.Rows, r => r["item"]!.ToString()!.StartsWith(cutting.Name));

        // The owner's personal spending goes through the expense screen, to Drawings.
        var cash = await api.IdAsync("ledger_accounts", "code", "CASH");
        var drawings = await api.IdAsync("ledger_accounts", "code", "DRAWINGS");
        var tea = await api.IdAsync("ledger_accounts", "code", "TEA");
        await api.PostAsync<VoucherDto>("accounts/vouchers", new VoucherDto(0, VoucherType.Expense, null, api.Today, DocStatus.Draft, cash, null, null, null, null,
            0, PaymentMode.Cash, null, "Home and tea", [new VoucherLineDto(drawings, null, null, null, 2000, 0, null), new VoucherLineDto(tea, null, null, null, 150, 0, null)], null, null, 0));

        // Today's rates: one page, only the edited rate changes.
        var rates = await api.GetAsync<List<RateRow>>($"masters/rates?search={Uri.EscapeDataString(plate.Name)}");
        Assert.Equal(80m, rates.Single().SalePrice);
        var r = await api.Client.PutAsJsonAsync("masters/rates", new[] { new RateChange(v, 84, 82, 72) }, Json);
        r.EnsureSuccessStatusCode();
        Assert.Equal(84m, (await api.GetAsync<List<RateRow>>($"masters/rates?search={Uri.EscapeDataString(plate.Name)}")).Single().SalePrice);
    }

    private async Task<decimal> BalanceAsync(long partyId) =>
        (await api.GetAsync<JsonElement>($"docs/party-standing?partyId={partyId}")).GetProperty("balance").GetDecimal();
}
