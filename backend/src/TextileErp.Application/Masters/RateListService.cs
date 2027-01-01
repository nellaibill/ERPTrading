using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Masters;

public record RateRow(long VariantId, string Item, string? Category, string? Uom, decimal Mrp, decimal SalePrice, decimal WholesalePrice, decimal PurchasePrice);
public record RateChange(long VariantId, decimal SalePrice, decimal WholesalePrice, decimal PurchasePrice);

/// <summary>
/// "Today's rates": the selling and buying rates of many items on one page, for shops whose rates change often (steel by the kg).
/// Saving changes only the rates that were edited; the next bills use them.
/// </summary>
public class RateListService(IAppDbContext db, ICurrentUser user)
{
    public async Task<List<RateRow>> ListAsync(string? search, long? categoryId, CancellationToken ct)
    {
        user.Require(Permissions.MastersView);
        var q = db.Set<ItemVariant>().AsNoTracking().Where(v => v.IsActive && v.Item!.IsActive);
        if (categoryId is { } c) q = q.Where(v => v.Item!.CategoryId == c);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = $"%{search.Trim()}%";
            q = q.Where(v => EF.Functions.ILike(v.Item!.Name, s) || EF.Functions.ILike(v.Item.Code, s) || EF.Functions.ILike(v.Sku, s)
                             || (v.Size != null && EF.Functions.ILike(v.Size, s)));
        }
        var rows = await q.OrderBy(v => v.Item!.Category!.Name).ThenBy(v => v.Item!.Name).ThenBy(v => v.Size).ThenBy(v => v.Color).Take(500)
            .Select(v => new { v.Id, v.Item!.Name, v.Size, v.Color, Category = v.Item.Category!.Name, Uom = v.Item.Uom!.Code, v.Mrp, v.SalePrice, v.WholesalePrice, v.PurchasePrice })
            .ToListAsync(ct);
        return rows.Select(r => new RateRow(r.Id, string.Join(" ", new[] { r.Name, r.Size, r.Color }.Where(x => !string.IsNullOrWhiteSpace(x))),
            r.Category, r.Uom, r.Mrp, r.SalePrice, r.WholesalePrice, r.PurchasePrice)).ToList();
    }

    /// <summary>Saves the edited rates. A sale rate above the MRP raises the MRP to it (selling above MRP is not allowed).</summary>
    public async Task<(int Changed, int MrpRaised)> SaveAsync(List<RateChange> changes, CancellationToken ct)
    {
        user.Require(Permissions.MastersEdit);
        if (changes.Any(c => c.SalePrice < 0 || c.WholesalePrice < 0 || c.PurchasePrice < 0)) throw new DomainException("Rates cannot be negative.");
        var ids = changes.Select(c => c.VariantId).ToList();
        var variants = await db.Set<ItemVariant>().Include(v => v.Item).Where(v => ids.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
        var (changed, raised) = (0, 0);
        foreach (var c in changes)
        {
            if (!variants.TryGetValue(c.VariantId, out var v)) throw new DomainException("An item on the list no longer exists: reload the page.");
            if ((v.SalePrice, v.WholesalePrice, v.PurchasePrice) == (c.SalePrice, c.WholesalePrice, c.PurchasePrice)) continue;
            (v.SalePrice, v.WholesalePrice, v.PurchasePrice) = (Money.R2(c.SalePrice), Money.R2(c.WholesalePrice), Money.R2(c.PurchasePrice));
            if (v.Mrp > 0 && v.SalePrice > v.Mrp) (v.Mrp, raised) = (v.SalePrice, raised + 1);
            changed++;
        }
        await db.SaveChangesAsync(ct);
        return (changed, raised);
    }
}
