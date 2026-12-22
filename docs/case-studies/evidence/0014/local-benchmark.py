"""Write bench.sql: the load test's 10 list requests (COUNT + page), old filter vs new filter,
each run N times through sp_executesql like EF does, reporting CPU ms and logical reads per request."""
import sys
N = int(sys.argv[1]) if len(sys.argv) > 1 else 40
COLS = ("[c].[Id], [c].[ApprovalRound], [c].[ContractType], [c].[CounterpartyName], [c].[CreatedAt], [c].[DeletedAt], "
        "[c].[Description], [c].[EndDate], [c].[ExpiringNotifiedAt], [c].[InitialEndDate], [c].[IsDeleted], [c].[OrganizationId], "
        "[c].[OwnerId], [c].[ReferenceNumber], [c].[RenewalNoticeDays], [c].[RenewalType], [c].[ReviewerId], [c].[RowVersion], "
        "[c].[StartDate], [c].[Status], [c].[TerminatedAt], [c].[TerminationReason], [c].[Title], [c].[UpdatedAt], [c].[Value]")
OLD = "(@ef_filter__p2 = CAST(1 AS bit) OR [c].[OrganizationId] = @ef_filter__TenantId)"
NEW = "[c].[OrganizationId] = @ef_filter__TenantId"
BASE = "[c].[IsDeleted] = CAST(0 AS bit) AND {T} AND ([c].[Status] <> 'Draft' OR [c].[OwnerId] = @owner)"
SEARCH = " AND ([c].[ReferenceNumber] LIKE @ts ESCAPE '\\' OR [c].[Title] LIKE @tc ESCAPE N'\\' OR [c].[CounterpartyName] LIKE @tc ESCAPE N'\\')"
cases = [
    # name, extra where, order by, offset, fetch
    ("default list",            "", "[c].[UpdatedAt] DESC", 0, 20),
    ("status=Active",           " AND [c].[Status] = 'Active'", "[c].[UpdatedAt] DESC", 0, 20),
    ("Active+Expired, Services", " AND [c].[Status] IN ('Active', 'Expired') AND [c].[ContractType] = 'Services'", "[c].[UpdatedAt] DESC", 0, 20),
    ("counterparty=granite",    " AND [c].[CounterpartyName] LIKE N'%granite%'", "[c].[UpdatedAt] DESC", 0, 20),
    ("q=contract 012",          SEARCH, "[c].[UpdatedAt] DESC", 0, 20),
    ("q=CTR-2026-01",           SEARCH.replace("@tc", "@tc2").replace("@ts", "@ts2"), "[c].[UpdatedAt] DESC", 0, 20),
    ("value range, Value desc", " AND [c].[Value] >= 50000 AND [c].[Value] <= 150000", "[c].[Value] DESC", 0, 20),
    ("sort counterparty, 100",  "", "[c].[CounterpartyName]", 0, 100),
    ("sort EndDate, page 150",  "", "[c].[EndDate]", 2980, 20),
    ("expiring soon",           " AND [c].[Status] = 'Active' AND DATEADD(day, CAST(-[c].[RenewalNoticeDays] AS int), [c].[EndDate]) <= @today", "[c].[UpdatedAt] DESC", 0, 20),
]
params = ("@ef_filter__p2 bit, @ef_filter__TenantId uniqueidentifier, @owner nvarchar(450), "
          "@ts varchar(20), @tc nvarchar(200), @ts2 varchar(20), @tc2 nvarchar(200), @today date")
out = ["SET NOCOUNT ON;",
       "DECLARE @org uniqueidentifier = (SELECT TOP 1 OrganizationId FROM Contracts);",
       "DECLARE @own nvarchar(450) = (SELECT Id FROM AspNetUsers WHERE UserName = 'viewer1');",
       "DROP TABLE IF EXISTS dbo.BenchResults; CREATE TABLE dbo.BenchResults (name nvarchar(60), form varchar(3), cpu_ms float, reads float, rows_counted int);",
       "DECLARE @i int, @cpu0 int, @rd0 bigint, @n int;",
       "DBCC FREEPROCCACHE WITH NO_INFOMSGS;"]
for name, extra, order, off, fetch in cases:
    for form, t in (("old", OLD), ("new", NEW)):
        where = BASE.replace("{T}", t) + extra
        count_sql = f"SELECT @cnt = COUNT(*) FROM [Contracts] AS [c] WHERE {where}"
        page_sql = f"SELECT {COLS} FROM [Contracts] AS [c] WHERE {where} ORDER BY {order} OFFSET {off} ROWS FETCH NEXT {fetch} ROWS ONLY"
        for kind, sql in (("count", count_sql), ("page", page_sql)):
            pass
        esc_c = count_sql.replace("'", "''")
        esc_p = page_sql.replace("'", "''")
        call = (f"EXEC sp_executesql N'{esc_c}', N'{params}, @cnt int OUTPUT', 0, @org, @own, 'contract 012%', N'%contract 012%', "
                f"'CTR-2026-01%', N'%CTR-2026-01%', '2026-12-22', @n OUTPUT; "
                f"EXEC sp_executesql N'{esc_p}', N'{params}', 0, @org, @own, 'contract 012%', N'%contract 012%', "
                f"'CTR-2026-01%', N'%CTR-2026-01%', '2026-12-22';")
        out.append(f"-- {name} {form}")
        out.append(call)  # warm up and compile
        out.append("SELECT @cpu0 = cpu_time, @rd0 = logical_reads FROM sys.dm_exec_requests WHERE session_id = @@SPID; SET @i = 0;")
        out.append(f"WHILE @i < {N} BEGIN {call} SET @i += 1; END;")
        out.append(f"INSERT dbo.BenchResults SELECT N'{name}', '{form}', (cpu_time - @cpu0) * 1.0 / {N}, (logical_reads - @rd0) * 1.0 / {N}, @n "
                   "FROM sys.dm_exec_requests WHERE session_id = @@SPID;")
out.append("""SELECT o.name AS request, o.rows_counted AS matches,
  CAST(o.cpu_ms AS decimal(8,2)) AS old_cpu_ms, CAST(n.cpu_ms AS decimal(8,2)) AS new_cpu_ms,
  CAST(o.reads AS int) AS old_reads, CAST(n.reads AS int) AS new_reads
FROM dbo.BenchResults o JOIN dbo.BenchResults n ON n.name = o.name AND n.form = 'new' WHERE o.form = 'old';
SELECT CAST(SUM(CASE form WHEN 'old' THEN cpu_ms END) AS decimal(8,1)) AS old_total_cpu_ms,
       CAST(SUM(CASE form WHEN 'new' THEN cpu_ms END) AS decimal(8,1)) AS new_total_cpu_ms FROM dbo.BenchResults;""")
open('bench.sql', 'w').write("\n".join(out) + "\n")
