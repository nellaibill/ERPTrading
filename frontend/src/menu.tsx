import type { ReactNode } from 'react'
import {
  AccountBookOutlined,
  BarChartOutlined,
  DashboardOutlined,
  DatabaseOutlined,
  HomeOutlined,
  PlusOutlined,
  SettingOutlined,
  ShopOutlined,
  ShoppingCartOutlined,
  ShoppingOutlined,
} from '@ant-design/icons'
import { P } from './auth/store'

export type MenuLeaf = {
  path: string; label: string; perm?: string
  /** Left out of the menu in simple mode (Company & settings): pages a small shop rarely opens. They still open from links. */
  advanced?: boolean
  /** Left out in simple mode while the shop has only one stock location (godown and shop count as two). */
  manyLocations?: boolean
}
export type MenuGroup = { key: string; label: string; icon: ReactNode; perm?: string; path?: string; children?: MenuLeaf[] }

/**
 * The navigation tree: eight headings, what a shop does every day first, books and settings last. Item masters sit with
 * stock, customers and suppliers with accounts, salesmen with users. Items the user has no permission for are hidden,
 * and so is a heading left with nothing in it.
 */
export const menu: MenuGroup[] = [
  { key: 'dashboard', label: 'Dashboard', icon: <DashboardOutlined />, path: '/' },
  {
    key: 'pos',
    label: 'Sales counter',
    icon: <ShopOutlined />,
    children: [
      { path: '/pos', label: 'Billing', perm: P.PosBill },
      { path: '/pos/returns', label: 'Returns & exchange', perm: P.PosReturn },
      { path: '/pos/shifts', label: 'Shifts', perm: P.PosShift },
    ],
  },
  {
    key: 'sales',
    label: 'Sales',
    icon: <ShoppingCartOutlined />,
    children: [
      { path: '/docs/SalesInvoice', label: 'Sales invoices', perm: P.SalesView },
      { path: '/docs/Estimate', label: 'Estimates', perm: P.SalesView },
      { path: '/docs/DeliveryChallan', label: 'Delivery challans', perm: P.SalesView },
      { path: '/docs/Quotation', label: 'Quotations', perm: P.SalesView, advanced: true },
      { path: '/docs/SalesOrder', label: 'Sales orders', perm: P.SalesView, advanced: true },
      { path: '/docs/SalesReturn', label: 'Sales returns', perm: P.SalesView },
      { path: '/masters/agents', label: 'Agents / brokers', perm: P.MastersView, advanced: true },
    ],
  },
  {
    key: 'purchase',
    label: 'Purchase',
    icon: <ShoppingOutlined />,
    children: [
      // A purchase invoice takes the goods into stock by itself: one screen for a small shop.
      { path: '/docs/PurchaseInvoice', label: 'Purchase invoices', perm: P.PurchaseView },
      { path: '/docs/PurchaseOrder', label: 'Purchase orders', perm: P.PurchaseView, advanced: true },
      { path: '/docs/GoodsReceipt', label: 'Goods receipts (GRN)', perm: P.PurchaseView, advanced: true },
      { path: '/docs/PurchaseReturn', label: 'Purchase returns', perm: P.PurchaseView },
    ],
  },
  {
    key: 'inventory',
    label: 'Items & stock',
    icon: <DatabaseOutlined />,
    children: [
      { path: '/masters/items', label: 'Items', perm: P.MastersView },
      { path: '/masters/rates', label: "Today's rates", perm: P.MastersView },
      { path: '/inventory/stock', label: 'Stock enquiry', perm: P.InventoryView },
      { path: '/inventory/journals/Opening', label: 'Opening stock', perm: P.InventoryView },
      { path: '/inventory/labels', label: 'Barcode labels', perm: P.InventoryView },
      { path: '/inventory/journals/Transfer', label: 'Stock transfers', perm: P.InventoryView, manyLocations: true },
      { path: '/inventory/journals/Adjustment', label: 'Adjustments', perm: P.InventoryView },
      { path: '/inventory/journals/StockCount', label: 'Physical stock count', perm: P.InventoryView },
      { path: '/masters/categories', label: 'Categories', perm: P.MastersView },
      { path: '/masters/brands', label: 'Brands', perm: P.MastersView },
      { path: '/masters/tax-groups', label: 'Tax groups (GST)', perm: P.MastersView },
      { path: '/masters/uoms', label: 'Units of measure', perm: P.MastersView, advanced: true },
      { path: '/masters/price-lists', label: 'Price lists', perm: P.MastersView, advanced: true },
    ],
  },
  {
    key: 'accounts',
    label: 'Accounts',
    icon: <AccountBookOutlined />,
    children: [
      { path: '/masters/parties', label: 'Customers & suppliers', perm: P.MastersView },
      { path: '/accounts/vouchers', label: 'Vouchers', perm: P.AccountsView },
      { path: '/accounts/ledger', label: 'Ledger statement', perm: P.AccountsView },
      { path: '/accounts/reminders', label: 'Payment reminders', perm: P.AccountsView },
      { path: '/accounts/bank-reco', label: 'Bank reconciliation', perm: P.AccountsView, advanced: true },
      { path: '/accounts/fixed-assets', label: 'Fixed assets', perm: P.AccountsView, advanced: true },
      { path: '/accounts/chart', label: 'Chart of accounts', perm: P.AccountsView, advanced: true },
    ],
  },
  { key: 'reports', label: 'Reports', icon: <BarChartOutlined />, path: '/reports', perm: P.ReportsView },
  {
    key: 'admin',
    label: 'Administration',
    icon: <SettingOutlined />,
    children: [
      { path: '/admin/company', label: 'Company & settings', perm: P.AdminSettings },
      { path: '/admin/users', label: 'Users', perm: P.AdminUsers },
      { path: '/masters/salesmen', label: 'Salesmen', perm: P.MastersView },
      { path: '/admin/terminals', label: 'POS terminals', perm: P.AdminSettings },
      { path: '/admin/number-series', label: 'Number series', perm: P.AdminSettings },
      { path: '/admin/financial-years', label: 'Financial years', perm: P.AdminSettings },
      { path: '/admin/import', label: 'Import from Excel', perm: P.AdminSettings },
      { path: '/admin/roles', label: 'Roles & permissions', perm: P.AdminRoles, advanced: true },
      { path: '/admin/branches', label: 'Branches', perm: P.AdminSettings, advanced: true },
      { path: '/admin/locations', label: 'Locations', perm: P.AdminSettings, advanced: true },
      { path: '/admin/audit', label: 'Audit log', perm: P.AdminAudit, advanced: true },
    ],
  },
]

/** The phone's bottom bar: the places a shop opens most, then More for the whole menu. */
export const bottomBar: { path: string; label: string; icon: ReactNode; perm?: string; primary?: boolean }[] = [
  { path: '/', label: 'Home', icon: <HomeOutlined /> },
  { path: '/docs/SalesInvoice', label: 'Sales', icon: <ShoppingCartOutlined />, perm: P.SalesView },
  { path: '/pos', label: 'New bill', icon: <PlusOutlined />, perm: P.PosBill, primary: true },
  { path: '/inventory/stock', label: 'Stock', icon: <DatabaseOutlined />, perm: P.InventoryView },
]

/** Paths that have a page so far. The menu hides the rest until their phase is built. */
export const builtPaths = new Set<string>()
