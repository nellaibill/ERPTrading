import { useState } from 'react'
import { App as AntApp, Button, Card, Flex, Input, InputNumber, Table, Typography } from 'antd'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { api } from '../../api/client'
import { P, useCan } from '../../auth/store'
import { EntitySelect } from '../../components/EntitySelect'
import { errorText } from '../../components/forms'

type Rate = { variantId: number; item: string; category?: string; uom?: string; mrp: number; salePrice: number; wholesalePrice: number; purchasePrice: number }
type Field = 'salePrice' | 'wholesalePrice' | 'purchasePrice'

/** "Today's rates": change the rates of many items on one page, for shops whose rates move often (steel by the kg). */
export function RatesPage() {
  const { message } = AntApp.useApp()
  const can = useCan()
  const qc = useQueryClient()
  const [search, setSearch] = useState('')
  const [categoryId, setCategoryId] = useState<number | undefined>()
  const [edits, setEdits] = useState<Record<number, Rate>>({})
  const [saving, setSaving] = useState(false)
  const editable = can(P.MastersEdit)

  const list = useQuery({
    queryKey: ['rates', search, categoryId],
    queryFn: () => api.get<Rate[]>('/masters/rates', { search: search || undefined, categoryId }),
  })
  const rows = (list.data ?? []).map((r) => edits[r.variantId] ?? r)
  const changed = Object.keys(edits).length

  const edit = (r: Rate, field: Field, value: number | null) =>
    setEdits((cur) => ({ ...cur, [r.variantId]: { ...(cur[r.variantId] ?? r), [field]: value ?? 0 } }))

  const save = async () => {
    setSaving(true)
    try {
      const res = await api.put<{ changed: number; mrpRaised: number }>('/masters/rates', Object.values(edits).map((r) => ({
        variantId: r.variantId, salePrice: r.salePrice, wholesalePrice: r.wholesalePrice, purchasePrice: r.purchasePrice,
      })))
      message.success(`Saved ${res.changed} rate${res.changed === 1 ? '' : 's'}${res.mrpRaised ? `; MRP raised to the sale rate on ${res.mrpRaised}` : ''}. New bills use them.`)
      setEdits({})
      qc.invalidateQueries({ queryKey: ['rates'] })
    } catch (e) {
      message.error(errorText(e))
    } finally {
      setSaving(false)
    }
  }

  const rateInput = (field: Field, label: string) => ({
    title: label, width: 120, align: 'right' as const,
    render: (_: unknown, r: Rate) => editable
      ? <InputNumber size="small" min={0} precision={2} value={r[field]} style={{ width: 100 }} aria-label={`${label} of ${r.item}`} onChange={(v) => edit(r, field, v)} />
      : r[field].toFixed(2),
  })

  return (
    <Card title="Today's rates" extra={editable && (
      <Button type="primary" disabled={!changed} loading={saving} onClick={save}>{changed ? `Save ${changed} change${changed === 1 ? '' : 's'}` : 'Save'}</Button>
    )}>
      <Typography.Paragraph type="secondary" style={{ marginTop: 0 }}>
        Change the rates that moved today and save once. Rates are per the item's unit (per kg for goods sold by weight).
      </Typography.Paragraph>
      <Flex gap={8} wrap style={{ marginBottom: 12 }}>
        <Input.Search allowClear placeholder="Search item, size or code" style={{ maxWidth: 280 }} onSearch={setSearch} />
        <div style={{ minWidth: 200 }}><EntitySelect url="/masters/categories" value={categoryId} onChange={(v) => setCategoryId(v ?? undefined)} placeholder="All categories" /></div>
      </Flex>
      <Table<Rate> rowKey="variantId" size="small" loading={list.isLoading} dataSource={rows} pagination={{ pageSize: 50, hideOnSinglePage: true }}
        scroll={{ x: 560 }}
        columns={[
          {
            title: 'Item', render: (_, r) => (
              <>
                <div style={{ fontWeight: edits[r.variantId] ? 600 : undefined }}>{r.item}</div>
                <Typography.Text type="secondary" style={{ fontSize: 12 }}>{[r.category, r.uom && `per ${r.uom}`].filter(Boolean).join(' · ')}</Typography.Text>
              </>
            ),
          },
          rateInput('salePrice', 'Sale rate'),
          rateInput('wholesalePrice', 'Wholesale rate'),
          rateInput('purchasePrice', 'Purchase rate'),
        ]} />
    </Card>
  )
}
