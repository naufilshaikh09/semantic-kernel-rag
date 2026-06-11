const BASE_URL = '/api'

export async function chatOnce(message: string): Promise<string> {
  const res = await fetch(`${BASE_URL}/chat`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ message }),
  })
  if (!res.ok) throw new Error(`Chat failed: ${res.statusText}`)
  const data = await res.json() as { reply: string }
  return data.reply
}

export async function* chatStreamFetch(
  message: string,
  signal?: AbortSignal
): AsyncGenerator<string> {
  const res = await fetch(
    `${BASE_URL}/chat/stream?message=${encodeURIComponent(message)}`,
    { signal }
  )
  if (!res.ok || !res.body) throw new Error(`Stream failed: ${res.statusText}`)

  const reader = res.body.getReader()
  const decoder = new TextDecoder()

  try {
    while (true) {
      const { done, value } = await reader.read()
      if (done) break
      const text = decoder.decode(value, { stream: true })
      const lines = text.split('\n')
      for (const line of lines) {
        if (line.startsWith('data: ')) {
          const data = line.slice(6)
          if (data.trimEnd() === '[DONE]') return
          if (data) yield data
        }
      }
    }
  } finally {
    reader.releaseLock()
  }
}

export async function listDocuments(): Promise<string[]> {
  const res = await fetch(`${BASE_URL}/documents`)
  if (!res.ok) throw new Error('Failed to list documents')
  return res.json() as Promise<string[]>
}

export async function uploadDocument(file: File): Promise<void> {
  const form = new FormData()
  form.append('file', file)
  const res = await fetch(`${BASE_URL}/documents/upload`, {
    method: 'POST',
    body: form,
  })
  if (!res.ok) {
    let detail = res.statusText
    try {
      const body = await res.json() as Record<string, unknown>
      detail = (body.error ?? body.Error ?? body.detail ?? body.title ?? res.statusText) as string
    } catch { /* non-JSON response */ }
    throw new Error(String(detail))
  }
}
