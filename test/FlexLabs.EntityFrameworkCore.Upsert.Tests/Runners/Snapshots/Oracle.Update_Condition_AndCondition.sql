MERGE INTO "TestEntity" t
USING (SELECT :p0 AS "ID", :p1 AS "Name", :p2 AS "Status", :p3 AS "Total" FROM dual) s
ON (t."ID" = s."ID")
WHEN NOT MATCHED THEN INSERT ("ID", "Name", "Status", "Total")
VALUES (s."ID", s."Name", s."Status", s."Total")
WHEN MATCHED THEN UPDATE SET t."Name" = :p4
WHERE ( t."Total" > :p5 ) AND ( t."Status" != s."Status" OR ( t."Status" IS NULL AND s."Status" IS NOT NULL ) OR ( t."Status" IS NOT NULL AND s."Status" IS NULL ) )
