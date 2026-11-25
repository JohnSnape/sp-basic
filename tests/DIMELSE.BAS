' A static array exists from the start even when its DIM line never runs (DIM in an ELSE)
IF 1 THEN PRINT "then branch" ELSE DIM q(5)
q(3) = 7
PRINT q(3); UBOUND(q)
END
