import { check } from 'k6';
import http from 'k6/http';

const profile = __ENV.LAB_PROFILE || 'smoke';
const baseUrl = (__ENV.LAB_BASE_URL || 'http://127.0.0.1:5141').replace(/\/+$/, '');
const expectedVersion = Number(__ENV.LAB_EXPECTED_VERSION || '1');

const profiles = {
    smoke: {
        executor: 'shared-iterations',
        vus: 1,
        iterations: 1,
        maxDuration: '15s',
    },
    fixed: {
        executor: 'constant-arrival-rate',
        rate: 10,
        timeUnit: '1s',
        duration: '30s',
        preAllocatedVUs: 12,
        maxVUs: 30,
        gracefulStop: '5s',
    },
    ramp: {
        executor: 'ramping-arrival-rate',
        startRate: 10,
        timeUnit: '1s',
        preAllocatedVUs: 30,
        maxVUs: 80,
        gracefulStop: '5s',
        stages: [
            { duration: '5s', target: 10 },
            { duration: '5s', target: 30 },
            { duration: '5s', target: 30 },
            { duration: '5s', target: 60 },
            { duration: '10s', target: 60 },
            { duration: '5s', target: 10 },
        ],
    },
};

if (!Object.prototype.hasOwnProperty.call(profiles, profile)) {
    throw new Error('LAB_PROFILE must be smoke, fixed, or ramp.');
}
if (!/^https?:\/\/[^\s/?#@]+$/.test(baseUrl)) {
    throw new Error('LAB_BASE_URL must be an HTTP origin without credentials, a path, or a query.');
}
if (!Number.isSafeInteger(expectedVersion) || expectedVersion < 1) {
    throw new Error('LAB_EXPECTED_VERSION must be a positive integer.');
}

const limits = {
    http_req_duration: 'p(95)<300',
    http_req_failed: 'rate<0.01',
    checks: 'rate==1',
};
if (profile !== 'smoke') {
    limits.dropped_iterations = 'count==0';
}

export const options = {
    scenarios: { product_api: profiles[profile] },
    summaryTrendStats: ['p(95)'],
    thresholds: Object.fromEntries(Object.entries(limits).map(([metric, limit]) => [metric, [limit]])),
};

const requestOptions = {
    headers: { Host: 'products.demo' },
    redirects: 0,
    responseCallback: http.expectedStatuses(200),
    responseType: 'text',
    timeout: '5s',
};

export default function () {
    const response = http.get(`${baseUrl}/products/1?view=summary`, requestOptions);
    let product;
    try {
        product = response.json();
    } catch {
        product = null;
    }

    check(response, {
        'HTTP status is 200': (result) => result.status === 200,
        'Product id and version match': () => product?.id === 1 && product.version === expectedVersion,
    });
}

export function handleSummary(data) {
    const { metrics } = data;
    const thresholdResults = {
        http_req_duration: metrics.http_req_duration?.thresholds?.[limits.http_req_duration]?.ok === true,
        http_req_failed: metrics.http_req_failed?.thresholds?.[limits.http_req_failed]?.ok === true,
        checks: metrics.checks?.thresholds?.[limits.checks]?.ok === true,
        dropped_iterations: null,
    };
    const droppedIterations = metrics.dropped_iterations?.values?.count ?? 0;
    if (profile !== 'smoke') {
        // k6 can omit the counter and its verdict when no iterations were dropped.
        thresholdResults.dropped_iterations =
            metrics.dropped_iterations?.thresholds?.[limits.dropped_iterations]?.ok ?? droppedIterations === 0;
    }

    const result = {
        profile,
        requests: metrics.http_reqs?.values?.count ?? 0,
        rps: metrics.http_reqs?.values?.rate ?? 0,
        p95Ms: metrics.http_req_duration?.values?.['p(95)'] ?? null,
        errorRate: metrics.http_req_failed?.values?.rate ?? null,
        checkRate: metrics.checks?.values?.rate ?? null,
        droppedIterations,
        thresholdsPassed: Object.values(thresholdResults).every((verdict) => verdict !== false),
        thresholdResults,
    };

    const verdict = (passed) => passed === null ? 'N/A' : (passed ? 'PASS' : 'FAIL');
    const number = (value) => value === null ? 'N/A' : value.toFixed(2);
    const percent = (rate) => rate === null ? 'N/A' : `${(rate * 100).toFixed(2)}%`;
    return {
        stdout: [
            '',
            `Product API | ${profile} | ${verdict(result.thresholdsPassed)}`,
            `Requests: ${result.requests} (${number(result.rps)} req/s)`,
            `P95 (ms): ${number(result.p95Ms)} | <300 | ${verdict(thresholdResults.http_req_duration)}`,
            `HTTP error rate: ${percent(result.errorRate)} | <1% | ${verdict(thresholdResults.http_req_failed)}`,
            `Checks passed: ${percent(result.checkRate)} | 100% | ${verdict(thresholdResults.checks)}`,
            `Dropped iterations: ${result.droppedIterations} | ${verdict(thresholdResults.dropped_iterations)}`,
            `K6_RESULT ${JSON.stringify(result)}`,
            '',
        ].join('\n'),
    };
}
