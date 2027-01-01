using Microsoft.EntityFrameworkCore;
using TradingErp.Domain;

namespace TradingErp.Application.Masters;

public partial class VariantService
{
    /// <summary>
    /// Resolves a scanned code: an item barcode, a roll/lot barcode, or an exact SKU.
    /// With a location, the result carries the stock there (for a roll, that roll's remaining length).
    /// </summary>
    public async Task<VariantInfo> LookupAsync(string code, long? locationId, CancellationToken ct)
    {
        code = (code ?? "").Trim();
        var variant = await Infos(db.Set<ItemVariant>().AsNoTracking().Where(v => v.Barcode == code || v.Sku == code.ToUpper()))
            .FirstOrDefaultAsync(ct);
        if (variant is not null)
            return locationId is > 0 ? variant with { Stock = await StockAsync(variant.VariantId, locationId.Value, null, ct) } : variant;

        var lot = await db.Set<Lot>().AsNoTracking().FirstOrDefaultAsync(l => l.Barcode == code, ct)
                  ?? throw new NotFoundException("Barcode", code);
        var info = await GetAsync(lot.VariantId, ct);
        return info with
        {
            LotId = lot.Id, LotNo = lot.LotNo, Shade = lot.Shade,
            Stock = locationId is > 0 ? await StockAsync(lot.VariantId, locationId.Value, lot.Id, ct) : null,
        };
    }

    /// <summary>Search with stock at a location (sum over lots).</summary>
    public async Task<List<VariantInfo>> SearchWithStockAsync(string? term, int take, long locationId, CancellationToken ct)
    {
        var list = await SearchAsync(term, take, ct);
        var ids = list.Select(v => v.VariantId).ToList();
        var stock = await db.Set<StockBalance>().Where(b => b.LocationId == locationId && ids.Contains(b.VariantId))
            .GroupBy(b => b.VariantId).Select(g => new { g.Key, Qty = g.Sum(b => b.Quantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Qty, ct);
        return list.Select(v => v with { Stock = stock.GetValueOrDefault(v.VariantId) }).ToList();
    }

    /// <summary>
    /// The counter's tap tiles: the sizes and colours sold on the most counter bills at this location in the last 60 days
    /// (cancelled bills left out), with the stock there. Fabric sold by length is included: a tap asks for the length.
    /// </summary>
    public async Task<List<VariantInfo>> BestSellersAsync(long locationId, int take, CancellationToken ct)
    {
        var from = IndiaTime.Today.AddDays(-60);
        var top = await db.Set<TradeLine>().AsNoTracking()
            .Where(l => l.Document!.Type == DocType.SalesInvoice && l.Document.Channel == SalesChannel.Counter
                        && l.Document.Status == DocStatus.Posted && l.Document.LocationId == locationId && l.Document.Date >= from
                        && l.Variant!.IsActive && l.Variant.Item!.IsActive)
            .GroupBy(l => l.VariantId)
            // Bills, not quantity: metres of fabric would otherwise outrank pieces.
            .Select(g => new { VariantId = g.Key, Bills = g.Select(l => l.TradeDocumentId).Distinct().Count(), Qty = g.Sum(l => l.Qty) })
            .OrderByDescending(x => x.Bills).ThenByDescending(x => x.Qty).ThenBy(x => x.VariantId)
            .Take(Math.Clamp(take, 1, 16))
            .Select(x => x.VariantId)
            .ToListAsync(ct);
        if (top.Count == 0) return [];
        var infos = await GetManyAsync(top, ct);
        var stock = await db.Set<StockBalance>().Where(b => b.LocationId == locationId && top.Contains(b.VariantId))
            .GroupBy(b => b.VariantId).Select(g => new { g.Key, Qty = g.Sum(b => b.Quantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Qty, ct);
        return infos.Select(v => v with { Stock = stock.GetValueOrDefault(v.VariantId) }).OrderBy(v => top.IndexOf(v.VariantId)).ToList();
    }

    private async Task<decimal> StockAsync(long variantId, long locationId, long? lotId, CancellationToken ct) =>
        await db.Set<StockBalance>().Where(b => b.VariantId == variantId && b.LocationId == locationId && (lotId == null || b.LotId == lotId))
            .SumAsync(b => (decimal?)b.Quantity, ct) ?? 0;
}
