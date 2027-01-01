import { Suspense, useEffect, useMemo, useState } from 'react'
import { Avatar, Button, Drawer, Dropdown, Grid, Layout, Menu, Modal, Select, Space, Spin, Typography } from 'antd'
import { KeyOutlined, LogoutOutlined, MenuFoldOutlined, MenuOutlined, MenuUnfoldOutlined, TeamOutlined, UserOutlined } from '@ant-design/icons'
import { matchPath, Navigate, Outlet, useLocation, useNavigate } from 'react-router'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { api, type Paged } from '../api/client'
import { ChangePasswordForm } from '../auth/LoginPage'
import { hasPermission, useAuth, type UserProfile } from '../auth/store'
import { LicenceBanner, pathFeatures, useFeature } from '../licence'
import { bottomBar, menu, type MenuLeaf } from '../menu'
import { useCompany } from '../pages/admin/CompanyPage'

const { Header, Sider, Content } = Layout
/** Menu key of the EasyBilling Staff link, which opens the add-on in a new tab instead of a page here. */
const STAFF = 'staff-payroll'

export function AppLayout({ routePatterns }: { routePatterns: string[] }) {
  const { user, branchId, refreshToken, setBranch, setUser, clear } = useAuth()
  const nav = useNavigate()
  const loc = useLocation()
  const qc = useQueryClient()
  const [collapsed, setCollapsed] = useState(false)
  const [pwOpen, setPwOpen] = useState(false)
  const [menuOpen, setMenuOpen] = useState(false)
  // Phones (below 768 px) get a slide-out menu and a bottom bar instead of the side menu.
  const mobile = !(Grid.useBreakpoint().md ?? window.innerWidth >= 768)

  // The saved profile may be stale (an admin changed this user's role or branches): refresh it once per page load.
  const signedIn = !!user
  useEffect(() => {
    if (signedIn) api.get<UserProfile>('/auth/me').then(setUser).catch(() => undefined)
  }, [signedIn, setUser])

  const has = useFeature()
  // Screens outside the shop's plan (Silver / Gold / Platinum) are left out of the menu.
  const exists = (path: string) => routePatterns.some((p) => matchPath(p, path)) && has(pathFeatures[path])

  // Simple mode (Company & settings, on unless the owner turns it off) leaves rarely used pages out of the menu.
  const ready = signedIn && !user?.mustChangePassword
  const company = useCompany(ready)
  const simple = company.data?.simpleMode ?? true
  const locations = useQuery({
    queryKey: ['locations-count'], staleTime: 300_000, enabled: ready && simple,
    queryFn: () => api.get<Paged<unknown>>('/masters/locations', { pageSize: 1, active: true }),
  })
  const oneLocation = (locations.data?.total ?? 2) <= 1
  const shown = (c: MenuLeaf) => !(simple && (c.advanced || (c.manyLocations && oneLocation)))

  // EasyBilling Staff (attendance and payroll) is an add-on on the same PC: its menu item shows only while it is installed and running.
  const staff = useQuery({
    queryKey: ['staff-link'], staleTime: 300_000, enabled: ready, retry: false,
    queryFn: () => api.get<{ available: boolean; port: number }>('/staff-link'),
  })
  const staffUrl = staff.data?.available ? `http://${window.location.hostname}:${staff.data.port}` : null

  const items = useMemo(
    () =>
      menu
        .map((g) => {
          if (g.path) return exists(g.path) && hasPermission(user, g.perm) ? { key: g.path, icon: g.icon, label: g.label } : null
          const children = (g.children ?? [])
            .filter((c) => exists(c.path) && hasPermission(user, c.perm) && shown(c))
            .map((c) => ({ key: c.path, label: c.label }))
          return children.length ? { key: g.key, icon: g.icon, label: g.label, children } : null
        })
        .filter((x) => x !== null)
        .concat(staffUrl ? [{ key: STAFF, icon: <TeamOutlined />, label: 'Staff & Payroll' }] : []),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [user, routePatterns, has, simple, oneLocation, staffUrl],
  )

  if (!user) return <Navigate to="/login" replace state={{ from: loc.pathname }} />

  const selected = menu.flatMap((g) => (g.children ?? []).map((c) => c.path).concat(g.path ?? []))
    .filter((p) => p === '/' ? loc.pathname === '/' : loc.pathname.startsWith(p))
    .sort((a, b) => b.length - a.length)[0]
  const openGroup = menu.find((g) => g.children?.some((c) => c.path === selected))?.key
  const bottom = bottomBar.filter((b) => exists(b.path) && hasPermission(user, b.perm))
  const go = (path: string) => {
    if (path === STAFF) window.open(staffUrl!, '_blank', 'noopener')
    else nav(path)
    setMenuOpen(false)
  }
  const brand = (collapsed: boolean) => (
    <div className="brand">{collapsed ? 'EB' : 'EasyBilling Trading'}</div>
  )
  const sideMenu = (
    <Menu
      mode="inline"
      items={items}
      selectedKeys={selected ? [selected] : []}
      defaultOpenKeys={openGroup ? [openGroup] : []}
      style={{ borderInlineEnd: 0, padding: '6px 6px' }}
      onClick={(e) => go(e.key)}
    />
  )

  const logout = async () => {
    if (refreshToken) await api.post('/auth/logout', { refreshToken }).catch(() => undefined)
    clear()
    qc.clear()
    nav('/login')
  }

  return (
    <Layout style={{ minHeight: '100vh' }}>
      {!mobile && (
        <Sider collapsible collapsed={collapsed} trigger={null} width={232} theme="light" className="app-sider">
          {brand(collapsed)}
          {sideMenu}
        </Sider>
      )}
      {mobile && (
        <Drawer open={menuOpen} onClose={() => setMenuOpen(false)} placement="left" size={280} closable={false}
          styles={{ body: { padding: 0 } }} className="app-sider">
          {brand(false)}
          {sideMenu}
        </Drawer>
      )}
      <Layout style={{ minWidth: 0 }}>
        <Header className="app-header">
          {mobile
            ? <Button type="text" icon={<MenuOutlined />} onClick={() => setMenuOpen(true)} aria-label="Menu" />
            : <Button type="text" icon={collapsed ? <MenuUnfoldOutlined /> : <MenuFoldOutlined />} onClick={() => setCollapsed(!collapsed)} aria-label="Toggle menu" />}
          <Space size={mobile ? 'small' : 'middle'}>
            {user.branches.length > 1 && (
              <Select
                value={branchId}
                style={{ width: mobile ? 150 : 200 }}
                popupMatchSelectWidth={false}
                options={user.branches.map((b) => ({ value: b.id, label: b.name }))}
                onChange={(v) => {
                  setBranch(v)
                  qc.invalidateQueries()
                }}
              />
            )}
            <Dropdown
              menu={{
                items: [
                  ...(mobile ? [{ key: 'me', label: `${user.fullName} (${user.role})`, disabled: true }, { type: 'divider' as const }] : []),
                  { key: 'pw', icon: <KeyOutlined />, label: 'Change password', onClick: () => setPwOpen(true) },
                  { type: 'divider' },
                  { key: 'out', icon: <LogoutOutlined />, label: 'Sign out', onClick: logout },
                ],
              }}
            >
              <Space style={{ cursor: 'pointer' }}>
                <Avatar size="small" style={{ background: 'var(--brand)' }} icon={<UserOutlined />} />
                {!mobile && <Typography.Text>{user.fullName}</Typography.Text>}
                {!mobile && <Typography.Text type="secondary">({user.role})</Typography.Text>}
              </Space>
            </Dropdown>
          </Space>
        </Header>
        <Content className="app-content">
          {!user.mustChangePassword && <LicenceBanner />}
          <Suspense fallback={<Spin style={{ display: 'block', margin: 48 }} />}>
            {/* The server refuses everything else until the starting password is changed, so don't load the page yet. */}
            {user.mustChangePassword ? null : <Outlet />}
          </Suspense>
        </Content>
      </Layout>
      {mobile && !user.mustChangePassword && (
        <nav className="bottom-nav" aria-label="Quick menu">
          {bottom.map((b) => (
            <button key={b.path} type="button" onClick={() => go(b.path)}
              className={`${(b.path === '/' ? loc.pathname === '/' : loc.pathname.startsWith(b.path)) ? 'active' : ''} ${b.primary ? 'primary' : ''}`}>
              {b.icon}<span>{b.label}</span>
            </button>
          ))}
          <button type="button" className={menuOpen ? 'active' : ''} onClick={() => setMenuOpen(true)}>
            <MenuOutlined /><span>More</span>
          </button>
        </nav>
      )}
      <Modal
        title="Change password"
        open={pwOpen || user.mustChangePassword}
        closable={!user.mustChangePassword}
        mask={{ closable: !user.mustChangePassword }}
        keyboard={!user.mustChangePassword}
        onCancel={() => setPwOpen(false)}
        footer={null}
        destroyOnHidden
      >
        <ChangePasswordForm forced={user.mustChangePassword} onDone={() => setPwOpen(false)} />
      </Modal>
    </Layout>
  )
}
