export interface SourceChunk {
  documentName: string
  chunkIndex: number
  pageNumber: number
  excerpt: string
}

export interface Message {
  id: string
  role: 'user' | 'assistant'
  content: string
  timestamp: Date
  isStreaming?: boolean
  sources?: SourceChunk[]
}

export interface Conversation {
  id: string
  title: string
  messages: Message[]
  createdAt: Date
}
