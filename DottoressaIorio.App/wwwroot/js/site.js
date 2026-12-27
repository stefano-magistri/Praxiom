window._pdfTabs = window._pdfTabs || {};

window.jsPreparePdfTab = () => {
    var newTab = window.open('about:blank', '_blank');
    if (!newTab) {
        return null;
    }

    var id = 'pdf_' + Date.now().toString() + '_' + Math.floor(Math.random() * 1000000).toString();
    window._pdfTabs[id] = newTab;
    newTab.document.title = 'Generazione PDF...';
    newTab.document.body.style.margin = '0';
    newTab.document.body.innerHTML = "<div style='padding:24px;font-family:Arial,sans-serif;'>Generazione PDF in corso...</div>";
    return id;
}

window.jsClosePreparedPdfTab = (tabId) => {
    if (!tabId || !window._pdfTabs[tabId]) {
        return;
    }

    try {
        if (!window._pdfTabs[tabId].closed) {
            window._pdfTabs[tabId].close();
        }
    } finally {
        delete window._pdfTabs[tabId];
    }
}

window.jsSaveAsFile = (tabId, filename, byteBase64) => {
    var pdfDataUrl = 'data:application/pdf;base64,' + byteBase64;
    var targetTab = null;

    if (tabId && window._pdfTabs[tabId] && !window._pdfTabs[tabId].closed) {
        targetTab = window._pdfTabs[tabId];
    } else {
        targetTab = window.open('about:blank', '_blank');
    }

    if (!targetTab) {
        return;
    }

    targetTab.document.title = filename;
    targetTab.document.body.style.margin = '0';
    targetTab.document.body.innerHTML =
        "<iframe title='therapy-pdf' src='" + pdfDataUrl + "' style='border:0;width:100vw;height:100vh;'></iframe>";

    if (tabId) {
        delete window._pdfTabs[tabId];
    }
}

window.jsDownloadFile = async (url) => {
    const response = await fetch(url, {
        credentials: 'same-origin'
    });

    if (!response.ok) {
        throw new Error(`Download failed with status ${response.status}`);
    }

    const blob = await response.blob();
    const objectUrl = window.URL.createObjectURL(blob);
    const contentDisposition = response.headers.get('Content-Disposition') || '';
    const utf8Match = contentDisposition.match(/filename\*=UTF-8''([^;]+)/i);
    const quotedMatch = contentDisposition.match(/filename=\"([^\"]+)\"/i);
    const fallbackMatch = contentDisposition.match(/filename=([^;]+)/i);
    const rawFilename = utf8Match?.[1]
        || quotedMatch?.[1]
        || fallbackMatch?.[1]
        || 'export.csv';
    const filename = decodeURIComponent(rawFilename.trim().replace(/^\"|\"$/g, ''));

    try {
        const link = document.createElement('a');
        link.href = objectUrl;
        link.download = filename;
        link.style.display = 'none';
        document.body.appendChild(link);
        link.click();
        document.body.removeChild(link);
    } finally {
        window.setTimeout(() => window.URL.revokeObjectURL(objectUrl), 1000);
    }
};

window.dottoressaNotes = window.dottoressaNotes || {
    isTruncated: (element) => {
        if (!element) {
            return false;
        }

        return element.scrollHeight > element.clientHeight + 1;
    }
};

window.dottoressaRichText = (() => {
    const editors = {};

    const looksLikeHtml = (value) => /<[a-z!/][^>]*>/i.test(value || '');

    const setEditorValue = (quill, value) => {
        quill.setContents([]);
        if (!value) {
            return;
        }

        if (looksLikeHtml(value)) {
            quill.clipboard.dangerouslyPasteHTML(value);
            return;
        }

        quill.setText(value);
    };

    const getSemanticHtml = (quill) => {
        if (!quill || !quill.getText || !quill.getSemanticHTML) {
            return '';
        }

        if (quill.getText().trim().length === 0) {
            return '';
        }

        return quill.getSemanticHTML().trim();
    };

    const warnBeforeUnload = event => {
        event.preventDefault();
        event.returnValue = true;
    };

    // Compare Quill's own representation so legacy plain text and undo stay clean.
    const trackChanges = (instance, html) => {
        const dirty = html !== instance.savedHtml;
        if (!instance.beforeUnload || instance.dirty === dirty) return;
        instance.dirty = dirty;
        if (dirty) {
            window.addEventListener('beforeunload', instance.beforeUnload);
        } else {
            window.removeEventListener('beforeunload', instance.beforeUnload);
        }
    };

    return {
        init: (editorId, toolbarId, dotNetRef, initialValue, protectUnsavedChanges) => {
            const editorElement = document.getElementById(editorId);
            if (!editorElement) {
                return;
            }

            const quill = new Quill(editorElement, {
                theme: 'snow',
                placeholder: 'Scrivi la terapia...',
                modules: {
                    toolbar: `#${toolbarId}`
                }
            });

            quill.root.setAttribute('role', 'textbox');
            quill.root.setAttribute('aria-multiline', 'true');
            quill.root.setAttribute('aria-label', editorElement.dataset.editorLabel);
            const field = editorElement.closest('[data-html-editor-input-id]').dataset.htmlEditorInputId;
            quill.root.setAttribute('aria-describedby', field + '-help ' + field + '-errors');
            // Leave Tab to the browser so the editor is not a keyboard trap.
            quill.root.addEventListener('keydown', event => {
                if (event.key === 'Tab') event.stopImmediatePropagation();
            }, true);
            setEditorValue(quill, initialValue);
            const instance = {
                quill,
                dirty: false,
                savedHtml: getSemanticHtml(quill),
                beforeUnload: protectUnsavedChanges ? event => warnBeforeUnload(event) : null
            };
            editors[editorId] = instance;
            quill.on('text-change', (_, __, source) => {
                if (source !== 'user') {
                    return;
                }

                const html = getSemanticHtml(quill);
                trackChanges(instance, html);
                dotNetRef.invokeMethodAsync('OnHtmlChanged', html);
            });
        },
        setValue: (editorId, value) => {
            const instance = editors[editorId];
            if (!instance) {
                return;
            }

            setEditorValue(instance.quill, value);
            trackChanges(instance, getSemanticHtml(instance.quill));
        },
        confirmNavigation: editorId => {
            return !editors[editorId]?.dirty ||
                window.confirm('La terapia contiene modifiche non salvate. Vuoi uscire e perderle?');
        },
        markSaved: editorId => {
            const instance = editors[editorId];
            if (!instance) return;
            instance.savedHtml = getSemanticHtml(instance.quill);
            trackChanges(instance, instance.savedHtml);
        },
        dispose: (editorId) => {
            const instance = editors[editorId];
            if (!instance) {
                return;
            }

            if (instance.beforeUnload) window.removeEventListener('beforeunload', instance.beforeUnload);
            delete editors[editorId];
        }
    };
})();
