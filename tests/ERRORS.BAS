' Error trapping: ERR/ERL, RESUME NEXT, RESUME line, RESUME (retry),
' errors inside a SUB (the module's handler runs; RESUME NEXT goes on inside the SUB, RESUME
' line goes back to the module), ERROR n, file errors, overflow
' (division by zero is in DIVZERO.BAS: QB64-PE can't trap it, so it can't be the oracle there)
DECLARE SUB Risky (n%)
DEFINT A-Z
COMMON SHARED inSub
DIM a(1 TO 3)
ON ERROR GOTO 900
10 x = ASC("")
20 PRINT "after ASC"
30 a(4) = 1
40 PRINT "after subscript"
50 OPEN "MISSING.TXT" FOR INPUT AS #1
60 Risky 1: Risky 2
70 ERROR 200
80 idx = 0
90 d = a(idx) + 7
100 PRINT "retry worked, d ="; d
110 GOTO 300
200 PRINT "never printed"
300 OPEN "ERRTEST.DAT" FOR OUTPUT AS #2: PRINT #2, "only line": CLOSE #2
310 OPEN "ERRTEST.DAT" FOR INPUT AS #2
320 LINE INPUT #2, l$: PRINT "read: "; l$
330 LINE INPUT #2, l$
340 CLOSE #2
350 r = 32767: r = r + 1
360 PRINT "done"
370 END

900 PRINT "error"; ERR; "at line"; ERL
910 IF ERR = 9 AND ERL = 90 THEN idx = 1: RESUME
920 IF inSub = 2 THEN inSub = 0: RESUME 80
930 RESUME NEXT

SUB Risky (n)
    PRINT "in Risky"; n: inSub = n
    s$ = MID$("abc", 0, 1)
    PRINT "Risky"; n; "carried on after RESUME NEXT": inSub = 0
END SUB
