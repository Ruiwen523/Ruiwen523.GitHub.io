const queryForm = document.querySelector('#query-form');
const renameForm = document.querySelector('#rename-form');
const productId = document.querySelector('#product-id');
const policy = document.querySelector('#policy');
const observations = document.querySelector('#observations');
const requestTarget = document.querySelector('#request-target');
const queryStatus = document.querySelector('#query-status');
const fetchStatus = document.querySelector('#fetch-status');
const cacheControl = document.querySelector('#cache-control');
const etag = document.querySelector('#etag');
const productResult = document.querySelector('#product-result');
const getRequests = document.querySelector('#get-requests');
const sourceReads = document.querySelector('#source-reads');
const lastHttpStatus = document.querySelector('#last-http-status');
const lastBackendCache = document.querySelector('#last-backend-cache');
const renameName = document.querySelector('#rename-name');
const renameStatus = document.querySelector('#rename-status');
const revalidate = document.querySelector('#revalidate');
const controls = document.querySelectorAll('main button, main input, main select');
const empty = '—';

function setText(element, value) {
    element.textContent = value ?? empty;
}

function setBusy(busy) {
    for (const control of controls) {
        control.disabled = busy;
    }
    observations.setAttribute('aria-busy', String(busy));
}

function clearStats() {
    for (const field of [getRequests, sourceReads, lastHttpStatus, lastBackendCache]) {
        setText(field, empty);
    }
}

function clearQuery() {
    for (const field of [fetchStatus, cacheControl, etag, productResult]) {
        setText(field, empty);
    }
}

async function readStats(id) {
    const response = await fetch(`/lab/stats/${id}`, { cache: 'no-store' });
    if (!response.ok) {
        clearStats();
        return false;
    }

    const stats = await response.json();
    setText(getRequests, stats.getRequests);
    setText(sourceReads, stats.sourceReads);
    setText(lastHttpStatus, stats.lastHttpStatus);
    setText(lastBackendCache, stats.lastBackendCache);
    return true;
}

async function queryProduct(cacheMode) {
    const id = productId.value;
    const path = `/products/${id}?policy=${encodeURIComponent(policy.value)}`;
    setText(requestTarget, `GET ${path}`);
    setText(queryStatus, '查詢中…');
    setBusy(true);

    try {
        const response = await fetch(path, { cache: cacheMode });
        setText(fetchStatus, response.status);
        setText(cacheControl, response.headers.get('Cache-Control'));
        setText(etag, response.headers.get('ETag'));

        if (response.ok) {
            const product = await response.json();
            setText(productResult, JSON.stringify(product, null, 2));
            setText(queryStatus, `已讀取商品版本 ${product.version}。`);
        } else if (response.status === 304) {
            setText(productResult, empty);
            setText(queryStatus, 'Fetch 收到 304，這份回應沒有 JSON 本文。');
        } else {
            setText(productResult, empty);
            setText(queryStatus, `查詢失敗，HTTP ${response.status}。`);
        }
    } catch {
        clearQuery();
        setText(queryStatus, '無法取得商品，請確認本機 API 已啟動。');
    }

    try {
        if (!await readStats(id)) {
            queryStatus.textContent += ' 無法讀取 API 計數。';
        }
    } catch {
        clearStats();
        queryStatus.textContent += ' 無法讀取 API 計數。';
    } finally {
        setBusy(false);
    }
}

async function renameProduct() {
    const id = productId.value;
    const name = renameName.value.trim();
    if (!name) {
        setText(renameStatus, '請輸入商品名稱。');
        renameName.focus();
        return;
    }

    setText(renameStatus, '更新中…');
    setBusy(true);
    try {
        const response = await fetch(`/products/${id}`, {
            method: 'PATCH',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ name }),
        });
        if (!response.ok) {
            setText(renameStatus, `更新失敗，HTTP ${response.status}。`);
            return;
        }

        const product = await response.json();
        setText(renameStatus, `已更新為版本 ${product.version}。再次查詢比對回應。`);
    } catch {
        setText(renameStatus, '無法更新商品，請確認本機 API 已啟動。');
    } finally {
        setBusy(false);
    }
}

queryForm.addEventListener('submit', event => {
    event.preventDefault();
    void queryProduct('default');
});
revalidate.addEventListener('click', () => void queryProduct('no-cache'));
renameForm.addEventListener('submit', event => {
    event.preventDefault();
    void renameProduct();
});
productId.addEventListener('change', () => {
    clearQuery();
    clearStats();
    setText(requestTarget, '等待查詢');
    setText(queryStatus, '');
    setText(renameStatus, '');
});
