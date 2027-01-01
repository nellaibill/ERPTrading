-- EasyBilling Trading: welding shop demo data.
--
-- Clears bills, stock, vouchers, items and parties, then adds a small made-up welding materials shop:
--   3 purchase bills in the last 5 days, sales bills and estimates over the last 3 days and today,
--   receipts, a supplier payment and a few expenses. Dates are counted back from the day you run it.
-- Kept as they are: logins and passwords, roles, branches, locations, financial years, the chart of accounts, GST groups, units.
--
-- Run it on the trading app's database, for example:
--   psql -U postgres -d trading_demo -f welding-demo.sql        (or open it in pgAdmin's Query Tool and run it)
-- Then refresh the app in the browser. Every name is "Demo"; the GST numbers contain 0000, which is never issued.

BEGIN;

TRUNCATE audit_logs, reminder_logs, loyalty_entries, credit_vouchers, doc_payments, pos_cash_movements, pos_shifts,
  stock_journal_lines, stock_journals, stock_balances, stock_movements, lots, ledger_entries, voucher_lines, vouchers,
  trade_lines, trade_documents, price_list_items, price_lists, item_variants, items, brands, parties, agents, salesmans,
  number_series, categories RESTART IDENTITY;
ALTER SEQUENCE party_code_seq RESTART;
ALTER SEQUENCE barcode_seq RESTART;

UPDATE companies SET name = 'Demo Welding & Steel Traders', legal_name = 'Demo Welding & Steel Traders', gstin = '33AAACD0000A1Z2',
  state_code = '33', state_name = 'Tamil Nadu', address = '1, Demo Street', city = 'Coimbatore', pincode = '641001', phone = NULL,
  email = 'shop@demo.example', invoice_footer = 'Goods once sold cannot be taken back. Thank you, visit again!', updated_at = now();

INSERT INTO categories (name, is_active, created_at)
SELECT x, true, now() FROM unnest(ARRAY['MS Plates', 'Welding Rods', 'Angles & Pipes', 'Services', 'Others']) x;

-- ------------------------------------------------------------------ helpers (temporary: gone when the session ends)
CREATE OR REPLACE FUNCTION pg_temp.branch() RETURNS bigint LANGUAGE sql AS $$ SELECT id FROM branches ORDER BY id LIMIT 1 $$;
CREATE OR REPLACE FUNCTION pg_temp.loc() RETURNS bigint LANGUAGE sql AS
  $$ SELECT id FROM locations ORDER BY (code = 'SHOWROOM') DESC, id LIMIT 1 $$;

CREATE OR REPLACE FUNCTION pg_temp.fy(d date) RETURNS bigint LANGUAGE plpgsql AS $$
DECLARE r bigint;
BEGIN
  SELECT id INTO r FROM financial_years WHERE d BETWEEN start_date AND end_date;
  IF r IS NULL THEN RAISE EXCEPTION 'No financial year covers %: open the app once (it adds the year), then run this again.', d; END IF;
  RETURN r;
END $$;

CREATE OR REPLACE FUNCTION pg_temp.acc(c text) RETURNS bigint LANGUAGE plpgsql AS $$
DECLARE r bigint;
BEGIN
  SELECT id INTO r FROM ledger_accounts WHERE code = c;
  IF r IS NULL THEN RAISE EXCEPTION 'Account % is missing: start the latest app once (it adds it), then run this again.', c; END IF;
  RETURN r;
END $$;

CREATE OR REPLACE FUNCTION pg_temp.next_no(c text, d date) RETURNS text LANGUAGE plpgsql AS $$
DECLARE b bigint := pg_temp.branch(); f bigint := pg_temp.fy(d); n bigint; fc text;
BEGIN
  SELECT code INTO fc FROM financial_years WHERE id = f;
  UPDATE number_series SET next_number = next_number + 1 WHERE branch_id = b AND financial_year_id = f AND doc_code = c RETURNING next_number - 1 INTO n;
  IF n IS NULL THEN
    INSERT INTO number_series (branch_id, financial_year_id, doc_code, prefix, next_number, padding) VALUES (b, f, c, c, 2, 5);
    n := 1;
  END IF;
  RETURN c || '/' || fc || '/' || lpad(n::text, 5, '0');
END $$;

-- One ledger line; a negative amount goes to the other side, zero is skipped.
CREATE OR REPLACE FUNCTION pg_temp.led(st text, sid bigint, docno text, d date, a text, p bigint, dr numeric, cr numeric, narr text) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
  IF dr < 0 THEN cr := cr - dr; dr := 0; END IF;
  IF cr < 0 THEN dr := dr - cr; cr := 0; END IF;
  IF dr = 0 AND cr = 0 THEN RETURN; END IF;
  INSERT INTO ledger_entries (date, branch_id, financial_year_id, account_id, party_id, debit, credit, source_type, source_id, doc_no, narration, is_reversal, created_at)
  VALUES (d, pg_temp.branch(), pg_temp.fy(d), pg_temp.acc(a), p, dr, cr, st, sid, docno, narr, false, now());
END $$;

CREATE OR REPLACE FUNCTION pg_temp.item(c text, nm text, cat text, hsn text, unit text, kind text, sz text, rate numeric, cost numeric) RETURNS void LANGUAGE plpgsql AS $$
DECLARE i bigint;
BEGIN
  INSERT INTO items (code, name, category_id, hsn_code, uom_id, tax_group_id, kind, track_lots, reorder_level, is_active, created_at)
  VALUES (c, nm, (SELECT id FROM categories WHERE name = cat), hsn, (SELECT id FROM uoms WHERE code = unit),
          coalesce((SELECT id FROM tax_groups WHERE name = 'GST 18%'), (SELECT tax_group_id FROM tax_slabs WHERE rate_percent = 18 ORDER BY id LIMIT 1)),
          kind, false, CASE WHEN kind = 'Service' THEN 0 ELSE 100 END, true, now())
  RETURNING id INTO i;
  INSERT INTO item_variants (item_id, sku, barcode, size, mrp, sale_price, wholesale_price, purchase_price, is_active, created_at)
  VALUES (i, c || coalesce('-' || upper(replace(sz, ' ', '')), ''), nextval('barcode_seq')::text, sz, 0, rate, rate, cost, true, now());
END $$;

CREATE OR REPLACE FUNCTION pg_temp.party(kind text, nm text, gst text, city text, days int) RETURNS void LANGUAGE sql AS $$
  INSERT INTO parties (code, name, type, gstin, state_code, city, credit_limit, credit_days, opening_balance, is_active, created_at)
  VALUES ('P' || lpad(nextval('party_code_seq')::text, 5, '0'), nm, kind, gst, '33', city, CASE WHEN kind = 'Customer' THEN 500000 ELSE 0 END, days, 0, true, now())
$$;

-- A posted bill: lines are [item code, kg or qty, pieces]. Moves stock (not for services) and posts the accounts, as the app does.
CREATE OR REPLACE FUNCTION pg_temp.bill(typ text, pname text, ago int, lines jsonb, coolie numeric DEFAULT 0, freight numeric DEFAULT 0,
                                        ref text DEFAULT NULL, transport text DEFAULT NULL) RETURNS bigint LANGUAGE plpgsql AS $$
DECLARE
  d date := current_date - ago; b bigint := pg_temp.branch(); loc bigint := pg_temp.loc(); at timestamptz := now() - ago * interval '1 day';
  p parties%ROWTYPE; buying boolean := typ = 'PurchaseInvoice'; est boolean := typ = 'Estimate';
  doc bigint; docno text; l jsonb; n int := 0; lid bigint; it record; q numeric; pcs numeric; rate numeric; tx numeric; taxable numeric; c numeric;
  t_tax numeric := 0; t_gst numeric := 0; other numeric := coolie + freight; net numeric; ro numeric := 0; cost numeric; old_q numeric; narr text;
BEGIN
  SELECT * INTO p FROM parties WHERE name = pname;
  docno := pg_temp.next_no(CASE typ WHEN 'PurchaseInvoice' THEN 'PI' WHEN 'SalesInvoice' THEN 'SI' ELSE 'EST' END, d);
  INSERT INTO trade_documents (type, channel, doc_no, date, branch_id, financial_year_id, location_id, party_id, party_name, party_gstin, place_of_supply,
    is_inter_state, status, reference, reference_date, due_date, price_includes_tax, agent_commission_percent, transport, gross_amount, line_discount,
    bill_discount, taxable_amount, cgst, sgst, igst, other_charges, round_off, net_amount, tendered, change_given, posted_at, created_at, coolie, freight)
  VALUES (typ, 'Wholesale', docno, d, b, pg_temp.fy(d), loc, p.id, p.name, p.gstin, '33', false, 'Posted', ref, CASE WHEN ref IS NOT NULL THEN d - 1 END,
    CASE WHEN p.credit_days > 0 AND NOT est THEN d + p.credit_days END, false, 0, transport, 0, 0, 0, 0, 0, 0, 0, other, 0, 0, 0, 0, at, at, coolie, freight)
  RETURNING id INTO doc;

  FOR l IN SELECT * FROM jsonb_array_elements(lines) LOOP
    n := n + 1;
    SELECT v.id AS vid, i.name, v.size, i.hsn_code, u.code AS uom, i.kind, v.sale_price, v.purchase_price, coalesce(v.avg_cost, v.purchase_price) AS avg
      INTO it FROM item_variants v JOIN items i ON i.id = v.item_id JOIN uoms u ON u.id = i.uom_id WHERE i.code = l->>0;
    q := (l->>1)::numeric;
    pcs := coalesce((l->>2)::numeric, 0);
    rate := CASE WHEN buying THEN it.purchase_price ELSE it.sale_price END;
    taxable := round(q * rate, 2);
    tx := CASE WHEN est THEN 0 ELSE 18 END;
    c := round(taxable * tx / 200, 2);  -- CGST, and the same again for SGST
    cost := CASE WHEN it.kind = 'Service' THEN 0 WHEN buying THEN rate ELSE round(it.avg, 2) END;
    INSERT INTO trade_lines (trade_document_id, line_no, variant_id, description, hsn_code, uom, qty, rate, discount_percent, discount_amount,
      bill_discount_share, taxable_amount, tax_rate, cgst, sgst, igst, line_total, cost_rate, pieces)
    VALUES (doc, n, it.vid, trim(it.name || ' ' || coalesce(it.size, '')), it.hsn_code, it.uom, q, rate, 0, 0, 0, taxable, tx, c, c, 0, taxable + 2 * c, cost, pcs)
    RETURNING id INTO lid;
    t_tax := t_tax + taxable;
    t_gst := t_gst + c;
    IF it.kind <> 'Service' THEN
      INSERT INTO stock_movements (date, branch_id, location_id, variant_id, qty_in, qty_out, rate, doc_type, doc_id, doc_no, doc_line_id, is_reversal, created_at, sets_cost)
      VALUES (d, b, loc, it.vid, CASE WHEN buying THEN q ELSE 0 END, CASE WHEN buying THEN 0 ELSE q END, cost, typ, doc, docno, lid, false, at, buying);
      SELECT quantity INTO old_q FROM stock_balances WHERE location_id = loc AND variant_id = it.vid AND lot_id IS NULL;
      IF buying THEN
        UPDATE item_variants SET avg_cost = round((greatest(coalesce(old_q, 0), 0) * coalesce(avg_cost, 0) + q * rate) / (greatest(coalesce(old_q, 0), 0) + q), 4)
        WHERE id = it.vid;
      END IF;
      IF old_q IS NULL THEN
        INSERT INTO stock_balances (location_id, variant_id, quantity) VALUES (loc, it.vid, CASE WHEN buying THEN q ELSE -q END);
      ELSE
        UPDATE stock_balances SET quantity = quantity + CASE WHEN buying THEN q ELSE -q END WHERE location_id = loc AND variant_id = it.vid AND lot_id IS NULL;
      END IF;
    END IF;
  END LOOP;

  net := t_tax + 2 * t_gst + other;
  IF (SELECT round_off_totals FROM companies ORDER BY id LIMIT 1) THEN ro := round(net) - net; net := round(net); END IF;
  UPDATE trade_documents SET gross_amount = t_tax, taxable_amount = t_tax, cgst = t_gst, sgst = t_gst, round_off = ro, net_amount = net WHERE id = doc;

  narr := CASE typ WHEN 'PurchaseInvoice' THEN 'Purchase invoice' WHEN 'SalesInvoice' THEN 'Sales invoice' ELSE 'Estimate' END || ' ' || docno || ' - ' || p.name;
  IF buying THEN
    PERFORM pg_temp.led(typ, doc, docno, d, 'PURCHASE', NULL, t_tax, 0, narr);
    PERFORM pg_temp.led(typ, doc, docno, d, 'IN_CGST', NULL, t_gst, 0, narr);
    PERFORM pg_temp.led(typ, doc, docno, d, 'IN_SGST', NULL, t_gst, 0, narr);
    PERFORM pg_temp.led(typ, doc, docno, d, 'FREIGHT_IN', NULL, other, 0, narr);
    PERFORM pg_temp.led(typ, doc, docno, d, 'ROUND_OFF', NULL, ro, 0, narr);
    PERFORM pg_temp.led(typ, doc, docno, d, 'CREDITORS', p.id, 0, net, narr);
  ELSE
    PERFORM pg_temp.led(typ, doc, docno, d, 'DEBTORS', p.id, net, 0, narr);
    PERFORM pg_temp.led(typ, doc, docno, d, 'SALES', NULL, 0, t_tax, narr);
    PERFORM pg_temp.led(typ, doc, docno, d, 'OUT_CGST', NULL, 0, t_gst, narr);
    PERFORM pg_temp.led(typ, doc, docno, d, 'OUT_SGST', NULL, 0, t_gst, narr);
    PERFORM pg_temp.led(typ, doc, docno, d, 'FREIGHT_OUT', NULL, 0, other, narr);
    PERFORM pg_temp.led(typ, doc, docno, d, 'ROUND_OFF', NULL, 0, ro, narr);
  END IF;
  RETURN doc;
END $$;

-- A posted voucher. Receipt/Payment go to a party (pname) or an account (acc_code); Contra and Expense move money to acc_code.
CREATE OR REPLACE FUNCTION pg_temp.voucher(typ text, ago int, cb text, pname text, acc_code text, amt numeric, md text, ref text, narr text) RETURNS void LANGUAGE plpgsql AS $$
DECLARE
  d date := current_date - ago; at timestamptz := now() - ago * interval '1 day'; pid bigint; vid bigint; docno text;
  dr_acc text; dr_party bigint; cr_acc text; cr_party bigint;
BEGIN
  SELECT id INTO pid FROM parties WHERE name = pname;
  docno := pg_temp.next_no(CASE typ WHEN 'Receipt' THEN 'RCT' WHEN 'Payment' THEN 'PMT' WHEN 'Contra' THEN 'CTR' ELSE 'EXP' END, d);
  IF typ = 'Receipt' THEN
    dr_acc := cb; cr_acc := coalesce(acc_code, 'DEBTORS'); cr_party := pid;
  ELSIF typ = 'Payment' THEN
    dr_acc := coalesce(acc_code, 'CREDITORS'); dr_party := pid; cr_acc := cb;
  ELSE
    dr_acc := acc_code; cr_acc := cb;
  END IF;
  INSERT INTO vouchers (type, doc_no, date, branch_id, financial_year_id, status, cash_bank_account_id, party_id, amount, mode, reference, narration,
    posted_at, created_at, is_depreciation, tds_amount)
  VALUES (typ, docno, d, pg_temp.branch(), pg_temp.fy(d), 'Posted', pg_temp.acc(cb), pid, amt, md, ref, narr, at, at, false, 0)
  RETURNING id INTO vid;
  INSERT INTO voucher_lines (voucher_id, line_no, account_id, party_id, debit, credit, narration)
  VALUES (vid, 1, pg_temp.acc(dr_acc), dr_party, amt, 0, narr), (vid, 2, pg_temp.acc(cr_acc), cr_party, 0, amt, narr);
  PERFORM pg_temp.led('Voucher', vid, docno, d, dr_acc, dr_party, amt, 0, narr);
  PERFORM pg_temp.led('Voucher', vid, docno, d, cr_acc, cr_party, 0, amt, narr);
END $$;

-- ------------------------------------------------------------------ the shop
-- code, name, category, HSN, unit, kind, size, sale rate (per kg for steel), purchase rate
SELECT pg_temp.item('PLT-2',  'MS Plate 2 mm',       'MS Plates',      '7208',   'KG',  'Piece',   '8x4 ft', 80, 70);
SELECT pg_temp.item('PLT-3',  'MS Plate 3 mm',       'MS Plates',      '7208',   'KG',  'Piece',   '8x4 ft', 81, 71);
SELECT pg_temp.item('PLT-4',  'MS Plate 4 mm',       'MS Plates',      '7208',   'KG',  'Piece',   '8x4 ft', 81, 71);
SELECT pg_temp.item('ROD-30', 'Welding Rod 3 mm',    'Welding Rods',   '8311',   'KG',  'Piece',   '450 mm', 110, 94);
SELECT pg_temp.item('ANG-5',  'MS Angle 5 mm',       'Angles & Pipes', '7216',   'KG',  'Piece',   '40x40',  77, 67.5);
SELECT pg_temp.item('SQP-2',  'MS Square Pipe 2 mm', 'Angles & Pipes', '7306',   'KG',  'Piece',   '40x40',  85, 74.5);
SELECT pg_temp.item('CUT',    'Cutting Charges',     'Services',       '998898', 'PCS', 'Service', NULL,     50, 0);

INSERT INTO parties (code, name, type, state_code, credit_limit, credit_days, opening_balance, is_active, created_at)
VALUES ('WALKIN', 'Cash / Walk-in', 'Customer', '', 0, 0, 0, true, now());
SELECT pg_temp.party('Supplier', 'Demo Plate Mills',          '33AAACA0000A1Z5', 'Salem',      30);
SELECT pg_temp.party('Supplier', 'Demo Welding Rods Company', '33AAACE0000A1Z1', 'Chennai',    30);
SELECT pg_temp.party('Supplier', 'Demo Steel Sections',       '33AAACB0000A1Z4', 'Coimbatore', 30);
SELECT pg_temp.party('Customer', 'Demo Fabricators',          '33AAACG0000A1ZZ', 'Coimbatore', 30);
SELECT pg_temp.party('Customer', 'Demo Engineering Works',    '33AAACH0000A1ZY', 'Tiruppur',   30);
SELECT pg_temp.party('Customer', 'Demo Gate & Grill Works',   '33AAACJ0000A1ZW', 'Pollachi',   21);

DO $$
DECLARE x bigint;
BEGIN
  -- Money to start with.
  PERFORM pg_temp.voucher('Receipt', 6, 'BANK', NULL, 'CAPITAL', 500000, 'Bank', 'Capital introduced', 'Capital introduced');
  PERFORM pg_temp.voucher('Contra', 6, 'BANK', NULL, 'CASH', 20000, 'Cash', 'Cash withdrawn', 'Cash for the counter');

  -- Purchases: the last 5 days (kg weighed, with the sheet or length count).
  x := pg_temp.bill('PurchaseInvoice', 'Demo Plate Mills', 5, '[["PLT-2",468.2,10],["PLT-3",701.5,10],["PLT-4",745.9,8]]', 300, 1500, 'INV/4821', 'Demo Lorry Service');
  PERFORM pg_temp.bill('PurchaseInvoice', 'Demo Welding Rods Company', 4, '[["ROD-30",300]]', 0, 400, 'INV/2207');
  PERFORM pg_temp.bill('PurchaseInvoice', 'Demo Steel Sections', 2, '[["ANG-5",362.4,20],["SQP-2",208.1,15]]', 200, 800, 'INV/0935', 'Own vehicle');
  PERFORM pg_temp.voucher('Payment', 1, 'BANK', 'Demo Plate Mills', NULL, (SELECT net_amount FROM trade_documents WHERE id = x), 'Bank', 'NEFT 771204', 'Against INV/4821');

  -- Sales: the last 3 days.
  PERFORM pg_temp.bill('SalesInvoice', 'Demo Fabricators', 3, '[["PLT-3",140.6,2],["PLT-2",93.1,2]]', 100, 0, NULL, 'Demo Lorry Service');
  PERFORM pg_temp.bill('SalesInvoice', 'Demo Engineering Works', 2, '[["ANG-5",90.5,5],["CUT",6]]', 0, 300);
  PERFORM pg_temp.bill('Estimate', 'Demo Gate & Grill Works', 1, '[["SQP-2",55.8,4],["ROD-30",10]]', 100, 0);
  PERFORM pg_temp.voucher('Receipt', 1, 'BANK', 'Demo Fabricators', NULL, 10000, 'Bank', 'NEFT 482133', 'Part payment');

  -- Today: a walk-in's cash bill, a GST bill on credit and a walk-in's estimate paid by UPI.
  x := pg_temp.bill('SalesInvoice', 'Cash / Walk-in', 0, '[["ROD-30",5],["PLT-2",46.5,1],["CUT",2]]');
  PERFORM pg_temp.voucher('Receipt', 0, 'CASH', 'Cash / Walk-in', NULL, (SELECT net_amount FROM trade_documents WHERE id = x), 'Cash',
    (SELECT doc_no FROM trade_documents WHERE id = x), 'Received against ' || (SELECT doc_no FROM trade_documents WHERE id = x));
  PERFORM pg_temp.bill('SalesInvoice', 'Demo Gate & Grill Works', 0, '[["PLT-4",186.9,2],["SQP-2",41.6,3]]', 150, 500, NULL, 'Demo Lorry Service');
  x := pg_temp.bill('Estimate', 'Cash / Walk-in', 0, '[["ANG-5",36.2,2],["CUT",1]]');
  PERFORM pg_temp.voucher('Receipt', 0, 'BANK', 'Cash / Walk-in', NULL, (SELECT net_amount FROM trade_documents WHERE id = x), 'Upi',
    (SELECT doc_no FROM trade_documents WHERE id = x), 'Received against ' || (SELECT doc_no FROM trade_documents WHERE id = x));

  -- Expenses and the owner's drawings.
  PERFORM pg_temp.voucher('Expense', 2, 'CASH', NULL, 'DRAWINGS', 2000, 'Cash', 'Owner: home expenses', 'Owner: home expenses');
  PERFORM pg_temp.voucher('Expense', 1, 'CASH', NULL, 'TRANSPORT', 450, 'Cash', 'Auto hire for delivery', 'Auto hire for delivery');
  PERFORM pg_temp.voucher('Expense', 0, 'CASH', NULL, 'TEA', 120, 'Cash', 'Tea for staff and customers', 'Tea for staff and customers');
END $$;

COMMIT;
