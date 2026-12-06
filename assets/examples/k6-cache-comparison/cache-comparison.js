import { check } from 'k6';
import exec from 'k6/execution';
import http from 'k6/http';
import { Counter, Gauge } from 'k6/metrics';

const caseName = __ENV.LAB_CASE || 'warm';
const firstSeconds = 5;
const totalSeconds = 30;
const requestsPerSecond = 40;
const requestLimit = totalSeconds * requestsPerSecond;
const origins = {
    A: (__ENV.LAB_AP_A || 'http://127.0.0.1:5145').replace(/\/+$/, ''),
    B: (__ENV.LAB_AP_B || 'http://127.0.0.1:5146').replace(/\/+$/, ''),
};

if (!['warm', 'cold', 'outage'].includes(caseName)) {
    throw new Error('LAB_CASE must be warm, cold, or outage.');
}
if (Object.values(origins).some((origin) => !/^https?:\/\/[^\s/?#@]+$/.test(origin))) {
    throw new Error('LAB_AP_A and LAB_AP_B must be HTTP origins without credentials, paths, or queries.');
}

const pathCounts = new Counter('cache_paths');
const statsSamples = new Counter('cache_stats_samples');
const sqlReads = new Gauge('cache_sql_reads');
const responsePaths = ['normal', 'stale', 'sqlFallback', 'rejected503', 'other'];
const requestKeys = {
    first: 'purpose:load,window:first',
    total: 'purpose:load',
};
const gates = {
    p95: ['http_req_duration{purpose:load}', 'p(95)<300'],
    httpErrors: ['http_req_failed{purpose:load}', 'rate<0.01'],
    domainChecks: ['checks{purpose:load}', 'rate>0.99'],
    noDrops: ['dropped_iterations', 'count==0'],
    statsFirst: ['cache_stats_samples{window:first}', 'count==1'],
    statsTotal: ['cache_stats_samples{window:total}', 'count==1'],
};

const thresholds = Object.fromEntries(
    Object.values(gates).map(([metric, limit]) => [metric, [limit]]),
);
// A threshold also asks k6 to expose that tagged series in handleSummary().
for (const [window, key] of Object.entries(requestKeys)) {
    thresholds[`http_reqs{${key}}`] = ['count>=0'];
    thresholds[`http_reqs{${key},expected_response:true}`] = ['count>=0'];
    thresholds[`http_req_duration{${key},expected_response:true}`] = ['p(95)>=0'];
    for (const node of ['A', 'B']) {
        thresholds[`cache_sql_reads{window:${window},node:${node}}`] = ['value>=0'];
    }
}
thresholds['http_req_duration{purpose:load,window:first}'] = ['p(95)>=0'];
thresholds['http_req_failed{purpose:load,window:first}'] = ['rate>=0'];
thresholds['http_reqs{purpose:load,node:A}'] = ['count>=0'];
thresholds['http_reqs{purpose:load,node:B}'] = ['count>=0'];
for (const path of responsePaths) {
    thresholds[`cache_paths{path:${path}}`] = ['count>=0'];
}

const diagnosticScenario = {
    executor: 'shared-iterations',
    vus: 1,
    iterations: 1,
    maxDuration: '5s',
    gracefulStop: '1s',
};

export const options = {
    scenarios: {
        load: {
            executor: 'constant-arrival-rate',
            rate: requestsPerSecond,
            timeUnit: '1s',
            duration: `${totalSeconds}s`,
            preAllocatedVUs: 32,
            maxVUs: 80,
            gracefulStop: '5s',
        },
        stats_first: {
            ...diagnosticScenario,
            exec: 'sampleFirst',
            startTime: `${firstSeconds}s`,
        },
        stats_total: {
            ...diagnosticScenario,
            exec: 'sampleTotal',
            startTime: `${totalSeconds}s`,
        },
    },
    summaryTrendStats: ['p(95)'],
    thresholds,
};

const requestOptions = {
    headers: { Host: 'products.demo' },
    redirects: 0,
    responseCallback: http.expectedStatuses(200),
    responseType: 'text',
};

function readJson(response) {
    try {
        return response.json();
    } catch {
        return null;
    }
}

function readStats() {
    const requests = Object.fromEntries(Object.entries(origins).map(([node, origin]) => [node, {
        method: 'GET',
        url: `${origin}/lab/stats`,
        params: {
            ...requestOptions,
            tags: { purpose: 'stats', name: 'lab-stats' },
            timeout: '3s',
        },
    }]));
    const responses = http.batch(requests);
    const stats = {};
    for (const node of ['A', 'B']) {
        const response = responses[node];
        const body = response?.status === 200 ? readJson(response) : null;
        if (body?.node !== node || !Number.isSafeInteger(body.sourceReads) || body.sourceReads < 0) {
            return null;
        }
        stats[node] = body.sourceReads;
    }
    return stats;
}

export function setup() {
    const baseline = readStats();
    if (baseline === null) {
        throw new Error('Could not capture baseline SQL counters for both APs.');
    }
    return baseline;
}

export default function () {
    const index = exec.scenario.iterationInTest;
    // k6 can start an extra iteration at the duration boundary. Keep the HTTP workload equal.
    if (index >= requestLimit) return;
    const node = index % 2 === 0 ? 'A' : 'B';
    const productId = 1 + Math.floor(index / 2) % 10;
    const window = Date.now() - exec.scenario.startTime < firstSeconds * 1000 ? 'first' : 'remaining';
    const tags = { purpose: 'load', window, node, name: 'product-summary' };
    const response = http.get(`${origins[node]}/products/${productId}?view=summary`, {
        ...requestOptions,
        tags,
        timeout: '5s',
    });

    const product = response.status === 200 ? readJson(response) : null;
    check(response, {
        'HTTP 200 with expected product ID and version': () => product?.id === productId && product.version === 1,
    }, { purpose: 'load' });

    const path = response.headers['X-Cache-Path'];
    let bucket = 'other';
    if (response.status === 503) {
        bucket = 'rejected503';
    } else if (response.status === 200) {
        if (path === 'normal' || path === 'stale') bucket = path;
        if (path === 'sql-fallback') bucket = 'sqlFallback';
    }
    pathCounts.add(1, { path: bucket });
}

function sample(window, baseline) {
    const current = readStats();
    const valid = current !== null && current.A >= baseline.A && current.B >= baseline.B;
    statsSamples.add(valid ? 1 : 0, { window });
    if (valid) {
        for (const node of ['A', 'B']) {
            sqlReads.add(current[node] - baseline[node], { window, node });
        }
    }
}

export function sampleFirst(baseline) {
    sample('first', baseline);
}

export function sampleTotal(baseline) {
    sample('total', baseline);
}

function readWindow(metrics, window, seconds) {
    const key = requestKeys[window];
    const requests = metrics[`http_reqs{${key}}`]?.values.count ?? 0;
    const successes = metrics[`http_reqs{${key},expected_response:true}`]?.values.count ?? 0;
    const telemetryCaptured = metrics[`cache_stats_samples{window:${window}}`]?.values.count === 1;
    return {
        seconds,
        requests,
        rps: requests / seconds,
        p95Ms: metrics[`http_req_duration{${key}}`]?.values['p(95)'] ?? null,
        errorRate: metrics[`http_req_failed{${key}}`]?.values.rate ?? null,
        successRps: successes / seconds,
        successP95Ms: successes > 0
            ? metrics[`http_req_duration{${key},expected_response:true}`]?.values['p(95)'] ?? null
            : null,
        sqlA: telemetryCaptured ? metrics[`cache_sql_reads{window:${window},node:A}`]?.values.value ?? null : null,
        sqlB: telemetryCaptured ? metrics[`cache_sql_reads{window:${window},node:B}`]?.values.value ?? null : null,
        telemetryCaptured,
    };
}

export function handleSummary({ metrics }) {
    const thresholdResults = Object.fromEntries(Object.entries(gates).map(([name, [metric, limit]]) => [
        name,
        metrics[metric]?.thresholds?.[limit]?.ok === true,
    ]));
    const droppedIterations = metrics.dropped_iterations?.values.count ?? 0;
    if (metrics.dropped_iterations?.thresholds?.[gates.noDrops[1]] === undefined) {
        thresholdResults.noDrops = droppedIterations === 0;
    }
    const result = {
        case: caseName,
        first: readWindow(metrics, 'first', firstSeconds),
        total: readWindow(metrics, 'total', totalSeconds),
        droppedIterations,
        thresholdsPassed: Object.values(thresholdResults).every(Boolean),
        thresholdResults,
        paths: Object.fromEntries(responsePaths.map((path) => [path, metrics[`cache_paths{path:${path}}`]?.values.count ?? 0])),
        requestsA: metrics['http_reqs{purpose:load,node:A}']?.values.count ?? 0,
        requestsB: metrics['http_reqs{purpose:load,node:B}']?.values.count ?? 0,
    };

    const number = (value) => value === null ? 'N/A' : value.toFixed(2);
    const percent = (value) => value === null ? 'N/A' : `${(value * 100).toFixed(2)}%`;
    const windows = [result.first, result.total].map((window) =>
        `${window.seconds}s | ${window.requests} requests | ${number(window.rps)} req/s | ` +
        `P95 ${number(window.p95Ms)} ms | errors ${percent(window.errorRate)} | ` +
        `HTTP 200 ${number(window.successRps)} req/s, P95 ${number(window.successP95Ms)} ms | ` +
        `SQL A ${window.sqlA ?? 'N/A'}, B ${window.sqlB ?? 'N/A'}`,
    );
    return {
        stdout: [
            '',
            `Cache comparison | ${caseName} | ${result.thresholdsPassed ? 'PASS' : 'FAIL'}`,
            ...windows,
            `Requests A ${result.requestsA}, B ${result.requestsB} | dropped ${result.droppedIterations}`,
            `K6_RESULT ${JSON.stringify(result)}`,
            '',
        ].join('\n'),
    };
}
