' Control flow: SELECT CASE, DO/LOOP forms, WHILE/WEND, nested FOR with NEXT j, i,
' EXIT FOR/DO, GOSUB inside a SUB, ON n GOTO/GOSUB, recursion, SWAP, CONST, SHARED, arrays
DECLARE SUB Report (label$, n%)
DECLARE FUNCTION Fact& (n%)
DECLARE SUB Counter ()
DEFINT A-Z
CONST LIMIT = 5, TITLE$ = "Control test"
DIM SHARED Total AS LONG
DIM Grid(1 TO 3, 1 TO 3)
PRINT TITLE$

FOR i = 1 TO 3
    FOR j = 1 TO 3
        Grid(i, j) = i * 10 + j
NEXT j, i
PRINT Grid(1, 1); Grid(2, 3); Grid(3, 2)

FOR k = 1 TO LIMIT
    SELECT CASE k
        CASE 1: PRINT "one"
        CASE 2, 3: PRINT "two or three"
        CASE IS >= 5: PRINT "five or more"
        CASE ELSE: PRINT "other"; k
    END SELECT
NEXT k

s$ = "b"
SELECT CASE s$
    CASE "a" TO "c": PRINT "a to c"
    CASE ELSE: PRINT "no"
END SELECT

n = 0
DO
    n = n + 1
    IF n = 3 THEN EXIT DO
LOOP
PRINT "exit do at"; n

n = 10
DO WHILE n > 7: n = n - 1: LOOP
PRINT "while:"; n
DO: n = n + 2: LOOP UNTIL n >= 15
PRINT "until:"; n
WHILE n > 12
    n = n - 1
WEND
PRINT "wend:"; n

FOR x = 10 TO 1 STEP -3: PRINT x; : NEXT: PRINT
FOR x = 1 TO 100
    IF x * x > 50 THEN EXIT FOR
NEXT
PRINT "exit for at"; x

FOR c = 1 TO 3
    ON c GOTO 100, 200, 300
100 PRINT "goto one": GOTO 400
200 PRINT "goto two": GOTO 400
300 PRINT "goto three"
400 NEXT c

ON 2 GOSUB 500, 600
PRINT "Fact(10) ="; Fact&(10)
a = 1: b = 2: SWAP a, b: PRINT "swap:"; a; b
CALL Counter: CALL Counter: CALL Counter
PRINT "Total ="; Total
IF Total > 2 AND NOT (Total > 100) THEN PRINT "and/not ok" ELSE PRINT "bad"
IF 0 THEN PRINT "bad" ELSE IF 1 THEN PRINT "nested else-if ok"
t$ = ""
FOR q = 1 TO 5: t$ = t$ + CHR$(64 + q): NEXT
PRINT t$; LEN(t$); MID$(t$, 2)
END

500 PRINT "gosub 500": RETURN
600 PRINT "gosub 600": RETURN

SUB Counter
    SHARED Total AS LONG
    GOSUB AddOne
    Report "count", CINT(Total)
    EXIT SUB
AddOne:
    Total = Total + 1
    RETURN
END SUB

FUNCTION Fact& (n)
    IF n <= 1 THEN Fact& = 1 ELSE Fact& = n * Fact&(n - 1)
END FUNCTION

SUB Report (label$, n)
    PRINT label$; n
END SUB
