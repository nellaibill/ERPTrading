import { useState, type ReactNode } from 'react'
import { Col, Collapse, Form, Input, InputNumber, Row, Select, Switch, Typography, type FormInstance } from 'antd'
import { ApiError } from '../api/client'
import { EntitySelect } from './EntitySelect'

export type Field = {
  name: string
  label: string
  type?: 'text' | 'number' | 'money' | 'select' | 'switch' | 'textarea' | 'entity' | 'entities' | 'password' | 'custom'
  required?: boolean
  options?: { value: string | number | boolean; label: string }[]
  url?: string
  labelOf?: (r: any) => string
  span?: number
  min?: number
  precision?: number
  extra?: string
  placeholder?: string
  newOnly?: boolean
  maxLength?: number
  render?: (form: FormInstance) => ReactNode
  /** Folded under "More details" (still part of the form): fields most entries leave as they are. */
  more?: boolean
}

/**
 * The control for one field. A Form.Item passes id, value and onChange (checked for a switch) to its child:
 * they must reach the control, or typing never reaches the form and the label is not tied to the field.
 */
export function FieldInput({ f, form, ...bound }: { f: Field; form: FormInstance } & Record<string, any>) {
  switch (f.type) {
    case 'number':
      return <InputNumber {...bound} style={{ width: '100%' }} min={f.min} precision={f.precision} placeholder={f.placeholder} />
    case 'money':
      return <InputNumber {...bound} style={{ width: '100%' }} min={f.min ?? 0} precision={2} prefix="₹" placeholder={f.placeholder} />
    case 'select':
      return <Select {...bound} options={f.options} placeholder={f.placeholder} allowClear={!f.required} />
    case 'switch':
      return <Switch {...bound} />
    case 'textarea':
      return <Input.TextArea {...bound} rows={3} maxLength={f.maxLength} placeholder={f.placeholder} />
    case 'password':
      return <Input.Password {...bound} autoComplete="new-password" placeholder={f.placeholder} />
    case 'entity':
      return <EntitySelect {...bound} url={f.url!} labelOf={f.labelOf} placeholder={f.placeholder} />
    case 'entities':
      return <EntitySelect {...bound} url={f.url!} labelOf={f.labelOf} multiple placeholder={f.placeholder} />
    case 'custom':
      return <>{f.render?.(form)}</>
    default:
      return <Input {...bound} maxLength={f.maxLength ?? 200} placeholder={f.placeholder} />
  }
}

/** Renders a grid of fields inside an antd Form. */
export function FieldGrid({ fields, form, isNew }: { fields: Field[]; form: FormInstance; isNew: boolean }) {
  const shown = fields.filter((f) => !f.newOnly || isNew)
  const more = shown.filter((f) => f.more)
  return (
    <>
      <FieldRow fields={shown.filter((f) => !f.more)} form={form} />
      {more.length > 0 && <MoreDetails fields={more} form={form} />}
    </>
  )
}

/** The folded fields. Kept in the form while folded, and unfolded by itself when one of them has an error. */
function MoreDetails({ fields, form }: { fields: Field[]; form: FormInstance }) {
  const [open, setOpen] = useState(false)
  return (
    <Form.Item noStyle shouldUpdate>
      {() => {
        const hasError = form.getFieldsError(fields.map((f) => f.name)).some((e) => e.errors.length > 0)
        return (
          <Collapse ghost size="small" style={{ marginInline: -8, marginBottom: 8 }} activeKey={open || hasError ? ['more'] : []}
            onChange={(k) => setOpen((Array.isArray(k) ? k : [k]).includes('more'))}
            items={[{ key: 'more', forceRender: true, label: <Typography.Text type="secondary">More details</Typography.Text>,
              children: <FieldRow fields={fields} form={form} /> }]} />
        )
      }}
    </Form.Item>
  )
}

function FieldRow({ fields, form }: { fields: Field[]; form: FormInstance }) {
  return (
    <Row gutter={12}>
      {fields
        .map((f) => (
          <Col key={f.name} span={f.span ?? 12}>
            {f.type === 'custom' ? (
              <Form.Item label={f.label} extra={f.extra}>
                {f.render?.(form)}
              </Form.Item>
            ) : (
              <Form.Item
                name={f.name}
                label={f.label}
                extra={f.extra}
                valuePropName={f.type === 'switch' ? 'checked' : 'value'}
                rules={f.required ? [{ required: true, message: `${f.label} is required` }] : undefined}
              >
                <FieldInput f={f} form={form} />
              </Form.Item>
            )}
          </Col>
        ))}
    </Row>
  )
}

/** "Lines[0].Qty" or "lines[0].qty" (server spellings) as a form field path: ['lines', 0, 'qty']. */
const fieldPath = (key: string) =>
  key.replace(/\[(\d+)\]/g, '.$1').split('.').filter(Boolean)
    .map((p) => (/^\d+$/.test(p) ? Number(p) : p[0].toLowerCase() + p.slice(1)))

/**
 * Puts server-side validation messages next to the matching form fields.
 * Returns true only if every message found a field on this form: otherwise show the error as a message as well.
 */
export function showFieldErrors(form: FormInstance, err: unknown) {
  if (!(err instanceof ApiError) || !err.errors) return false
  const known = new Set(form.getFieldsError().map((f) => JSON.stringify(f.name)))
  let all = true
  const placed = Object.entries(err.errors).flatMap(([key, errors]) => {
    const name = fieldPath(key)
    if (known.has(JSON.stringify(name))) return [{ name, errors }]
    all = false
    return []
  })
  form.setFields(placed)
  return all && placed.length > 0
}

export const errorText = (e: unknown) => (e instanceof Error ? e.message : String(e))
