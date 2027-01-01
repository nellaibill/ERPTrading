// The app was called Textile ERP. Each browser keeps its saved login, receipt printing, paper size and counter under the new
// names. Imported first in main.tsx, so it runs before the login store reads its key.
for (const k of ['auth', 'autoprint', 'paper', 'terminal']) {
  const old = localStorage.getItem(`textile-erp-${k}`)
  if (old === null) continue
  if (localStorage.getItem(`trading-erp-${k}`) === null) localStorage.setItem(`trading-erp-${k}`, old)
  localStorage.removeItem(`textile-erp-${k}`)
}

export {}
