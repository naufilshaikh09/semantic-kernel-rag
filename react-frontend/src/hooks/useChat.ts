import { useState, useCallback, useRef } from 'react'
import { chatStreamFetch } from '@/api/client'
import type { HistoryMessage } from '@/api/client'
import type { Message } from '@/types'

export function useChat() {
  const [messages, setMessages] = useState<Message[]>([])
  const [isStreaming, setIsStreaming] = useState(false)
  const abortRef = useRef<AbortController | null>(null)

  const sendMessage = useCallback(async (text: string) => {
    if (isStreaming) return

    const userMsg: Message = {
      id: crypto.randomUUID(),
      role: 'user',
      content: text,
      timestamp: new Date(),
    }

    const assistantId = crypto.randomUUID()
    const assistantMsg: Message = {
      id: assistantId,
      role: 'assistant',
      content: '',
      timestamp: new Date(),
      isStreaming: true,
    }

    // Capture history before state update — does not include the current message
    const historySlice: HistoryMessage[] = messages
      .filter(m => !m.isStreaming)
      .slice(-10)
      .map(m => ({ role: m.role, content: m.content }))

    setMessages(prev => [...prev, userMsg, assistantMsg])
    setIsStreaming(true)

    abortRef.current = new AbortController()

    try {
      for await (const event of chatStreamFetch(text, historySlice, abortRef.current.signal)) {
        if (event.type === 'sources') {
          setMessages(prev =>
            prev.map(m =>
              m.id === assistantId ? { ...m, sources: event.sources } : m
            )
          )
        } else if (event.type === 'text') {
          setMessages(prev =>
            prev.map(m =>
              m.id === assistantId ? { ...m, content: m.content + event.delta } : m
            )
          )
        }
      }
    } catch (err) {
      if ((err as Error).name !== 'AbortError') {
        setMessages(prev =>
          prev.map(m =>
            m.id === assistantId
              ? { ...m, content: m.content || '[Error: failed to get a response]' }
              : m
          )
        )
      }
    } finally {
      setMessages(prev =>
        prev.map(m =>
          m.id === assistantId ? { ...m, isStreaming: false } : m
        )
      )
      setIsStreaming(false)
      abortRef.current = null
    }
  }, [isStreaming, messages])

  const clearMessages = useCallback(() => setMessages([]), [])

  const stopStreaming = useCallback(() => {
    abortRef.current?.abort()
  }, [])

  return { messages, isStreaming, sendMessage, clearMessages, stopStreaming }
}
