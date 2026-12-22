Load test LT-01 on QA, 50 users, no pause. Before: run 50970843231 (0.2.26). After: run 51055817135 (0.2.27).

== Before (0.2.26)
| | Result | Target | |
|---|---|---|---|
| p95 | 2019 ms | under 300 ms | ❌ |
| Errors | 0 (0.00%) | under 1% | ✅ |
| Request | Count | Median | p95 | Max | Errors |
|---|---|---|---|---|---|
| 100 per page by counterparty | 1229 | 1305 ms | 1604 ms | 1868 ms | 0 |
| counterparty contains | 1249 | 1221 ms | 1499 ms | 1742 ms | 0 |
| expiring soon | 1320 | 610 ms | 803 ms | 1025 ms | 0 |
| first page | 1287 | 1154 ms | 1456 ms | 1627 ms | 0 |
| page 150 by end date | 1337 | 1255 ms | 1531 ms | 1749 ms | 0 |
| reference number prefix | 1278 | 1830 ms | 2205 ms | 2562 ms | 0 |
| status Active | 1197 | 1105 ms | 1372 ms | 2201 ms | 0 |
| text search | 1292 | 1854 ms | 2250 ms | 2504 ms | 0 |
| two statuses and a type | 1216 | 604 ms | 787 ms | 958 ms | 0 |
| value range, highest first | 1296 | 808 ms | 1021 ms | 1145 ms | 0 |

== After (0.2.27)
| | Result | Target | |
|---|---|---|---|
| p95 | 1852 ms | under 300 ms | ❌ |
| Errors | 0 (0.00%) | under 1% | ✅ |
| Request | Count | Median | p95 | Max | Errors |
|---|---|---|---|---|---|
| 100 per page by counterparty | 1735 | 509 ms | 678 ms | 1006 ms | 0 |
| counterparty contains | 1655 | 1107 ms | 1509 ms | 1876 ms | 0 |
| expiring soon | 1747 | 571 ms | 766 ms | 959 ms | 0 |
| first page | 1755 | 499 ms | 653 ms | 902 ms | 0 |
| page 150 by end date | 1730 | 1130 ms | 1499 ms | 1838 ms | 0 |
| reference number prefix | 1706 | 1651 ms | 2149 ms | 2606 ms | 0 |
| status Active | 1654 | 485 ms | 646 ms | 842 ms | 0 |
| text search | 1693 | 1671 ms | 2230 ms | 2659 ms | 0 |
| two statuses and a type | 1741 | 562 ms | 766 ms | 1011 ms | 0 |
| value range, highest first | 1683 | 497 ms | 654 ms | 877 ms | 0 |

Database CPU (cpu_percent, 1-minute maximum) during each run, from Azure Monitor:
Before 04:18-04:28 UTC: 0 0 1 60 100 100 100 100 100 100 100
After  12:24-12:31 UTC: 1 100 100 100 100 100 100 100
