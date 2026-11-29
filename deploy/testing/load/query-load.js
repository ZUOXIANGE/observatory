import http from "k6/http";
import { check, sleep } from "k6";

export const options = {
  scenarios: {
    tenant_query: {
      executor: "constant-vus",
      vus: Number(__ENV.VUS || 20),
      duration: __ENV.DURATION || "2m"
    }
  },
  thresholds: {
    http_req_failed: ["rate<0.01"],
    http_req_duration: ["p(95)<3000"]
  }
};

const baseUrl = __ENV.OBSERVATORY_URL || "http://localhost:5080";
const token = __ENV.OBSERVATORY_TOKEN;

export default function () {
  const now = Date.now();
  const response = http.post(
    `${baseUrl}/api/v1/query/token`,
    JSON.stringify({
      sql: `
        SELECT service_name, COUNT(*) AS total
        FROM opentelemetry_logs
        WHERE timestamp >= now() - INTERVAL '1 hour'
        GROUP BY service_name
        ORDER BY total DESC
        LIMIT 20
      `,
      limit: 20
    }),
    {
      headers: {
        "Content-Type": "application/json",
        "X-Observatory-Token": token
      }
    }
  );

  check(response, {
    "business code is OK": (result) => result.json("code") === "OK"
  });
  sleep(0.5);
}
