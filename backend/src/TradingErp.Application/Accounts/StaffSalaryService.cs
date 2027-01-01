using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TradingErp.Domain;

namespace TradingErp.Application.Accounts;

/// <summary>A month's salary from EasyBilling Staff: what is paid in cash and by bank, after advances and deductions.</summary>
public record StaffSalaryRequest(string Month, decimal Cash, decimal Bank, int Staff);
public record StaffSalaryResult(string Month, List<string> Vouchers, decimal Total);

/// <summary>
/// Books the salary that EasyBilling Staff (attendance and payroll, an add-on on the same PC) approved for a month: one expense
/// voucher on Salaries &amp; Wages paid from cash and one paid from the bank. Sending a month again replaces its vouchers, and
/// sending it with nothing to pay (the month was reopened) cancels them, so the books always show the month once.
/// </summary>
public class StaffSalaryService(IAppDbContext db, VoucherService vouchers)
{
    public const string SalaryAccount = "SALARY";

    public async Task<StaffSalaryResult> BookAsync(StaffSalaryRequest r, CancellationToken ct)
    {
        if (!DateOnly.TryParseExact(r.Month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first))
            throw new DomainException("The month must look like 2026-12.");
        if (r.Cash < 0 || r.Bank < 0) throw new DomainException("Salary amounts cannot be negative.");
        var reference = $"SALARY {r.Month}";
        var date = first.AddMonths(1).AddDays(-1);
        var name = first.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

        var codes = await db.Set<LedgerAccount>().AsNoTracking().Where(a => a.Code == SalaryAccount || a.Code == SystemAccounts.Cash || a.Code == SystemAccounts.Bank)
            .ToDictionaryAsync(a => a.Code, a => a.Id, ct);
        var salary = codes.GetValueOrDefault(SalaryAccount);
        if (salary == 0) throw new DomainException("The Salaries & Wages account is missing.");
        var wanted = new (long Account, decimal Amount, PaymentMode Mode)[]
            { (codes[SystemAccounts.Cash], r.Cash, PaymentMode.Cash), (codes[SystemAccounts.Bank], r.Bank, PaymentMode.Bank) }
            .Where(x => x.Amount > 0).ToList();

        var existing = await db.Set<Voucher>().AsNoTracking()
            .Where(v => v.Reference == reference && v.Type == VoucherType.Expense && v.Status == DocStatus.Posted).ToListAsync(ct);
        var same = existing.Count == wanted.Count
                   && wanted.All(w => existing.Any(v => v.CashBankAccountId == w.Account && v.Amount == w.Amount));
        if (same) return new StaffSalaryResult(r.Month, existing.Select(v => v.DocNo).ToList(), wanted.Sum(w => w.Amount));

        foreach (var v in existing)
            await vouchers.CancelAsync(v.Id, "Replaced: EasyBilling Staff sent this month's salary again", ct);
        var booked = new List<string>();
        foreach (var (account, amount, mode) in wanted)
        {
            var v = await vouchers.CreateAsync(new VoucherDto(0, VoucherType.Expense, null, date, DocStatus.Draft, account, null, null, null, salary,
                amount, mode, reference, $"Salary for {name} ({r.Staff} staff), from EasyBilling Staff", [], null, null, 0), ct);
            booked.Add(v.DocNo!);
        }
        return new StaffSalaryResult(r.Month, booked, wanted.Sum(w => w.Amount));
    }
}
