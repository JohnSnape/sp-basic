' A QuickBASIC 4.5 / QBasic program, built for .NET by SP Basic.
' Press F5 to run it; click in the margin to set a breakpoint.
DECLARE SUB Squares (n AS INTEGER)

CLS
COLOR 14
PRINT "HELLO FROM QBASIC ON .NET"
COLOR 7
PRINT
total = 0
FOR i = 1 TO 10
    total = total + i
NEXT i
PRINT "1 + 2 + ... + 10 ="; total
Squares 5

SUB Squares (n AS INTEGER)
    FOR k = 1 TO n
        PRINT k; "squared is"; k * k
    NEXT k
END SUB
