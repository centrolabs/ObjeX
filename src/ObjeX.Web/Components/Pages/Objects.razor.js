// Sends files straight to PUT /api/upload, a few at a time, and reports to the page at most four times a second.
// The page decides keys and URLs; the files stay here, under the ids the page knows them by.

const parallel = 3;
const reportMs = 250;
const retryMs = 1000;
// Keeps every call to the page well below the circuit's 32 KB message limit, counted in UTF-8 bytes as sent.
const batchBytes = 16000;
const utf8 = new TextEncoder();

export function createUploader(page, tokenHeader, token) {
    const files = new Map();
    const waiting = [];
    const running = new Map();
    let reports = new Map();
    let timer = 0;
    let nextId = 1;
    let nextDrop = 1;
    let disposed = false;

    function report(event) {
        if (disposed) return;
        // Progress only replaces progress: the last word of a file always reaches the page.
        if (event.kind === "progress" && (reports.get(event.id)?.kind ?? "progress") !== "progress") return;
        reports.set(event.id, event);
        timer ||= setTimeout(flush, reportMs);
    }

    async function flush() {
        timer = 0;
        const pending = [...reports.values()];
        reports = new Map();
        for (const batch of batches(pending)) {
            try {
                await page.invokeMethodAsync("OnUploadEvents", batch);
            } catch {
                // The circuit is away, for example while it reconnects: keep what did not arrive, unless a newer report replaced it.
                for (const event of pending.slice(pending.indexOf(batch[0])))
                    if (!reports.has(event.id)) reports.set(event.id, event);
                if (!disposed) timer ||= setTimeout(flush, retryMs);
                return;
            }
        }
    }

    function pump() {
        while (running.size < parallel && waiting.length > 0) send(waiting.shift());
    }

    function send({ id, url, type }) {
        const file = files.get(id);
        if (!file) return report({ id, kind: "failed", status: 0, error: "The file is no longer available. Choose it again." });

        const xhr = new XMLHttpRequest();
        running.set(id, xhr);
        const end = event => {
            running.delete(id);
            report(event);
            pump();
        };
        xhr.upload.onprogress = e => report({ id, kind: "progress", loaded: e.loaded });
        xhr.onload = () => end(xhr.status >= 200 && xhr.status < 300
            ? { id, kind: "done" }
            : { id, kind: "failed", status: xhr.status, error: serverError(xhr) });
        xhr.onerror = () => end({ id, kind: "failed", status: 0 });
        xhr.onabort = () => end({ id, kind: "cancelled" });
        xhr.open("PUT", url);
        xhr.setRequestHeader(tokenHeader, token);
        xhr.setRequestHeader("Content-Type", type);
        xhr.send(file);
        report({ id, kind: "progress", loaded: 0 });
    }

    return {
        /** From OxDropZone and OxFileDrop: keeps the files and tells the page about them, one drop in one or more batches. */
        async add(entries) {
            const drop = nextDrop++;
            const added = entries.map(({ file, path }) => {
                const id = nextId++;
                files.set(id, file);
                return { id, path, size: file.size, type: file.type };
            });
            for (const batch of batches(added))
                await page.invokeMethodAsync("OnFilesAdded", drop, batch);
        },
        /** Queues files the page accepted: [{ id, url, type }]. */
        start(items) {
            waiting.push(...items);
            pump();
        },
        cancel(id) {
            const i = waiting.findIndex(w => w.id === id);
            if (i >= 0) {
                waiting.splice(i, 1);
                report({ id, kind: "cancelled" });
            }
            running.get(id)?.abort();
        },
        cancelAll() {
            for (const { id } of waiting.splice(0)) report({ id, kind: "cancelled" });
            for (const xhr of [...running.values()]) xhr.abort();
        },
        forget(ids) {
            for (const id of ids) files.delete(id);
        },
        dispose() {
            disposed = true;
            clearTimeout(timer);
            waiting.length = 0;
            for (const xhr of [...running.values()]) xhr.abort();
            files.clear();
        },
    };
}

function* batches(items) {
    let batch = [];
    let bytes = 0;
    for (const item of items) {
        const size = utf8.encode(JSON.stringify(item)).length + 1;
        if (batch.length > 0 && bytes + size > batchBytes) {
            yield batch;
            batch = [];
            bytes = 0;
        }
        batch.push(item);
        bytes += size;
    }
    if (batch.length > 0) yield batch;
}

function serverError(xhr) {
    try {
        return JSON.parse(xhr.responseText).error ?? null;
    } catch {
        return null;
    }
}

// Files on the clipboard (Cmd+V of a screenshot or of files copied in the Finder) go to the folder shown, like a drop.
// Text fields keep their own paste, and an open dialog takes none.
export function watchPaste(sink) {
    const onPaste = e => {
        if (e.target instanceof Element && e.target.closest("input, textarea, [contenteditable]")) return;
        if (document.querySelector(".rz-dialog")) return;
        const files = [...(e.clipboardData?.files ?? [])];
        if (files.length === 0) return;
        e.preventDefault();
        sink.add(files.map(file => ({ file, path: pastedName(file) })));
    };
    document.addEventListener("paste", onPaste);
    return { stop: () => document.removeEventListener("paste", onPaste) };
}

// A screenshot arrives as image.png every time; a timestamp keeps the next one from overwriting it.
function pastedName(file) {
    if (!/^image\.\w+$/i.test(file.name)) return file.name;
    const d = new Date();
    const two = n => String(n).padStart(2, "0");
    return `Pasted ${d.getFullYear()}-${two(d.getMonth() + 1)}-${two(d.getDate())} ${two(d.getHours())}.${two(d.getMinutes())}.${two(d.getSeconds())}`
        + file.name.slice(file.name.lastIndexOf("."));
}

// The grid by keyboard: ↑ ↓ move between rows, Enter opens the row, Space previews it, Delete or Backspace deletes the
// selection or else the row. Rows carry their key in data-ox-row and can take the focus (tabindex -1). Keys typed into
// a field, with a modifier, or while a dialog or a menu is open, stay with their owner. The listener runs in the capture
// phase and stops the keys it handles: RadzenDataGrid has its own cell navigation, which would otherwise take the arrows
// once the focus is inside the grid and move a cell highlight instead of the row.
export function watchKeys(page) {
    const rows = () => [...document.querySelectorAll(".rz-data-row[data-ox-row]")];

    const onKey = e => {
        if (e.metaKey || e.ctrlKey || e.altKey || e.defaultPrevented) return;
        if (e.target instanceof Element && e.target.closest("input, textarea, select, [contenteditable]")) return;
        if (document.querySelector(".rz-dialog, .ox-menu")) return;

        const row = document.activeElement?.closest?.(".rz-data-row[data-ox-row]") ?? null;
        const onRow = row !== null && document.activeElement === row;

        if (e.key === "ArrowDown" || e.key === "ArrowUp") {
            const list = rows();
            if (list.length === 0) return;
            e.preventDefault();
            e.stopPropagation();
            const at = row ? list.indexOf(row) : -1;
            const next = at < 0 ? (e.key === "ArrowDown" ? 0 : list.length - 1)
                : Math.min(list.length - 1, Math.max(0, at + (e.key === "ArrowDown" ? 1 : -1)));
            list[next].focus();
            list[next].scrollIntoView({ block: "nearest" });
        } else if (e.key === "Enter" && onRow) {
            e.preventDefault();
            e.stopPropagation();
            page.invokeMethodAsync("OpenRow", row.dataset.oxRow);
        } else if (e.key === " " && onRow) {
            e.preventDefault();
            e.stopPropagation();
            page.invokeMethodAsync("PreviewRow", row.dataset.oxRow);
        } else if (e.key === "Delete" || e.key === "Backspace") {
            e.preventDefault();
            e.stopPropagation();
            page.invokeMethodAsync("DeleteRows", row?.dataset.oxRow ?? null);
        }
    };

    document.addEventListener("keydown", onKey, true);
    return { stop: () => document.removeEventListener("keydown", onKey, true) };
}

// A form post the browser answers with a download. It targets a hidden frame, so the page fires no beforeunload
// (NavigationLock during uploads) and an error response lands in the frame instead of replacing the app.
export function postDownload(url, fields) {
    let frame = document.querySelector('iframe[name="ox-download"]');
    if (!frame) {
        frame = document.createElement('iframe');
        frame.name = 'ox-download';
        frame.hidden = true;
        document.body.append(frame);
    }
    const form = document.createElement('form');
    form.method = 'post';
    form.action = url;
    form.target = frame.name;
    form.hidden = true;
    for (const [name, value] of Object.entries(fields)) {
        const input = document.createElement('input');
        input.type = 'hidden';
        input.name = name;
        input.value = value;
        form.append(input);
    }
    document.body.append(form);
    form.submit();
    form.remove();
}

// The row a link preselected (?select=), scrolled to the middle and focused, so it shows the keyboard focus look.
export function focusRow(key) {
    const row = document.querySelector(`.rz-data-row[data-ox-row="${CSS.escape(key)}"]`);
    row?.scrollIntoView({ block: 'center' });
    row?.focus({ preventScroll: true });
}
