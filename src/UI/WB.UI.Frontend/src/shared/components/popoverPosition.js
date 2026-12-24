const viewportMargin = 4
// half of the arrow plus the rounded corner of the popover
const arrowInset = 10

// Keeps a popover centered on its trigger inside the viewport, `arrowLeft` is the trigger center within the popover.
export function clampPopoverLeft(left, popoverWidth, viewportWidth) {
    const maxLeft = viewportWidth - popoverWidth - viewportMargin
    const clampedLeft = Math.max(viewportMargin, Math.min(left, maxLeft))
    const triggerCenter = left + popoverWidth / 2 - clampedLeft

    return {
        left: clampedLeft,
        arrowLeft: Math.max(arrowInset, Math.min(triggerCenter, popoverWidth - arrowInset)),
    }
}
