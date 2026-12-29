INSERT INTO "TestEntity" AS "T" ("ID", "Name", "Status", "Total")
VALUES (@p0, @p1, @p2, @p3)
ON CONFLICT ("ID")
DO UPDATE SET "Name" = @p4
WHERE ( "T"."Total" > @p5 ) AND ( "T"."Status" != EXCLUDED."Status" OR ( "T"."Status" IS NULL AND EXCLUDED."Status" IS NOT NULL ) OR ( "T"."Status" IS NOT NULL AND EXCLUDED."Status" IS NULL ) )
