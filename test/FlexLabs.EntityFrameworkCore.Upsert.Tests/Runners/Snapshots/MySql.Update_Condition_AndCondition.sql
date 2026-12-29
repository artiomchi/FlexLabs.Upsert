INSERT INTO `TestEntity` (`ID`, `Name`, `Status`, `Total`)
VALUES (@p0, @p1, @p2, @p3)
ON DUPLICATE KEY UPDATE `Name` = IF (( `Total` > @p5 ) AND ( `Status` != VALUES(`Status`) OR ( `Status` IS NULL AND VALUES(`Status`) IS NOT NULL ) OR ( `Status` IS NOT NULL AND VALUES(`Status`) IS NULL ) ), @p4, `Name`)
