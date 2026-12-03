// Links the Day page's bar to the activity list, both ways. A bar segment and the row it belongs to share a data-link
// key: pointing at (or focusing) a segment marks its row and scrolls it into view if needed; pointing at a row marks
// all its segments. Blazor owns the elements; this only adds and removes the qh-linked class.

const LINKED = 'qh-linked';

export class BarLinks {
    constructor(root) {
        this.root = root;
        this.key = null;
        this.listeners = [];
        this.listen('mouseover', event => this.enter(event));
        this.listen('mouseout', event => this.leave(event));
        this.listen('focusin', event => this.enter(event));
        this.listen('focusout', event => this.leave(event));
    }

    listen(type, handler) {
        this.root.addEventListener(type, handler);
        this.listeners.push(() => this.root.removeEventListener(type, handler));
    }

    // Only segments of the bar and rows of the activity list take part; other elements carrying data-link don't.
    source(element) {
        const source = element?.closest?.('[data-bar-segment][data-link], .qh-activities tr[data-link]');
        return source && this.root.contains(source) ? source : null;
    }

    enter(event) {
        const source = this.source(event.target);
        if (!source) {
            return;
        }

        const key = source.dataset.link;
        if (key === this.key) {
            return;
        }

        this.clear();
        this.key = key;
        const fromBar = source.hasAttribute('data-bar-segment');
        for (const element of this.linked(key)) {
            if (element === source) {
                continue;
            }

            element.classList.add(LINKED);
            if (fromBar && element.tagName === 'TR') {
                this.reveal(element, source);
            }
        }
    }

    // Scrolls a row into the part of the window the bar doesn't cover. The bar is sticky, so once it's stuck below the
    // app bar it stays under the pointer while the rows move.
    reveal(row, segment) {
        const bar = segment.closest('[data-day-bar]');
        const top = bar ? bar.getBoundingClientRect().bottom : 0;
        const box = row.getBoundingClientRect();
        if (box.top < top) {
            window.scrollBy({ top: box.top - top - 8, behavior: 'auto' });
        } else if (box.bottom > window.innerHeight) {
            window.scrollBy({ top: box.bottom - window.innerHeight + 8, behavior: 'auto' });
        }
    }

    leave(event) {
        const source = this.source(event.target);
        if (!source || source.contains(event.relatedTarget)) {
            return;
        }

        this.clear();
    }

    linked(key) {
        const escaped = CSS.escape(key);
        return this.root.querySelectorAll(`[data-bar-segment][data-link="${escaped}"], .qh-activities tr[data-link="${escaped}"]`);
    }

    clear() {
        this.key = null;
        for (const element of this.root.querySelectorAll(`.${LINKED}`)) {
            element.classList.remove(LINKED);
        }
    }

    dispose() {
        this.clear();
        this.listeners.forEach(remove => remove());
    }
}
