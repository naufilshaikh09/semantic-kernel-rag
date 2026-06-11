import { cn } from '@/lib/utils'
import type { Message } from '@/types'

interface Props {
  message: Message
}

export function MessageBubble({ message }: Props) {
  const isUser = message.role === 'user'

  return (
    <div className={cn('flex w-full mb-4', isUser ? 'justify-end' : 'justify-start')}>
      {!isUser && (
        <div className="flex-shrink-0 w-7 h-7 rounded-full bg-violet-600 flex items-center justify-center text-xs font-bold text-white mr-2 mt-1">
          AI
        </div>
      )}
      <div
        className={cn(
          'max-w-[78%] rounded-2xl px-4 py-3 text-sm leading-relaxed whitespace-pre-wrap break-words',
          isUser
            ? 'bg-violet-600 text-white rounded-br-sm'
            : 'bg-[#1e1e1e] text-gray-100 rounded-bl-sm border border-[#2e2e2e]'
        )}
      >
        {message.content}
        {message.isStreaming && (
          <span className="inline-block w-1.5 h-4 ml-1 bg-current opacity-75 animate-pulse align-middle" />
        )}
        {!message.content && message.isStreaming && (
          <span className="text-gray-500 italic">Thinking...</span>
        )}

        {!isUser && message.sources && message.sources.length > 0 && (
          <div className="mt-2 pt-2 border-t border-[#2e2e2e] flex flex-wrap gap-1">
            {message.sources.map((src, i) => (
              <span
                key={i}
                title={src.excerpt}
                className="text-xs px-2 py-0.5 rounded-full bg-violet-900/40 text-violet-300 border border-violet-700/30 cursor-default"
              >
                {src.documentName}{src.pageNumber > 1 ? ` p.${src.pageNumber}` : ''}
              </span>
            ))}
          </div>
        )}
      </div>
      {isUser && (
        <div className="flex-shrink-0 w-7 h-7 rounded-full bg-[#2e2e2e] flex items-center justify-center text-xs font-bold text-gray-300 ml-2 mt-1">
          U
        </div>
      )}
    </div>
  )
}
