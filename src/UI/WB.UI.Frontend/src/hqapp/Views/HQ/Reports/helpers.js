import { isNumber, parseInt } from 'lodash-es'
import { getNumberLocale } from '~/shared/numberLocale'

export function formatNumber(value) {
    if (value == null || value == undefined)
        return value
    if (!isNumber(value)) {
        const parseRes = parseInt(value)
        if (isNaN(parseRes)) {
            return value
        }
        value = parseRes
    }

    return value.toLocaleString(getNumberLocale())
}
