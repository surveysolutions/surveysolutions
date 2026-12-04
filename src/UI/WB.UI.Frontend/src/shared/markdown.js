import { marked } from 'marked'
import { escape } from 'lodash-es'

export function renderMarkdownWithQuestionnaireTitle(text, title, options = {}) {
    const questionnaireTitle = title ?? ''
    const substitute = (value, replacement) => value?.replace(/%SURVEYNAME%|%QUESTIONNAIRE%/g, () => replacement)
    const escapedTitle = escape(questionnaireTitle)

    const walkTokens = token => {
        if (token.type === 'text' && !token.tokens) {
            token.text = substitute(token.text, escapedTitle)
        } else if (token.type === 'code' || token.type === 'codespan') {
            token.text = substitute(token.text, token.escaped ? escapedTitle : questionnaireTitle)
            if (token.type === 'code') token.lang = substitute(token.lang, escapedTitle)
        } else if (token.type === 'html') {
            token.text = substitute(token.text, questionnaireTitle)
        } else if (token.type === 'link' || token.type === 'image') {
            token.href = substitute(token.href, encodeURIComponent(questionnaireTitle))
            token.title = substitute(token.title, escapedTitle)
            if (token.type === 'image' && token.tokens) {
                const parser = new marked.Parser(options)
                const altText = parser.parseInline(token.tokens, new marked.TextRenderer())
                token.text = substitute(altText, escapedTitle)
                delete token.tokens
            }
        }
        return options.walkTokens?.(token)
    }

    return marked(text, { ...options, walkTokens })
}
