DECLARE SUB ShowItem (it AS ANY)
DECLARE FUNCTION FNSquare (x)
DECLARE FUNCTION Total# (q%, p#)
DEFINT A-Z
TYPE ItemRec
    Nam AS STRING * 12
    Qty AS INTEGER
    Price AS DOUBLE
END TYPE
COMMON SHARED Count
DIM SHARED Items(1 TO 3) AS ItemRec
REM DEF FN not supported by QB64-PE; see FNSquare FUNCTION below
10 CLS
20 COLOR 14, 1
30 LOCATE 2, 10: PRINT "QBasic feature test"
40 COLOR 7, 0
50 GOSUB 1000
60 PRINT "FNSquare(7) ="; FNSquare(7)
70 FOR i = 1 TO 3: ShowItem Items(i): NEXT i
80 PRINT USING "Grand total: $$#,###.##"; Total#(Items(1).Qty, Items(1).Price) + Total#(Items(2).Qty, Items(2).Price)
90 OPEN "TESTQB.DAT" FOR OUTPUT AS #1
100 FOR i = 1 TO 3: PRINT #1, RTRIM$(Items(i).Nam); ","; Items(i).Qty: NEXT i
110 CLOSE #1
120 OPEN "TESTQB.DAT" FOR INPUT AS #1
130 DO WHILE NOT EOF(1)
140   INPUT #1, n$, q
150   PRINT "Read back: "; n$; q
160 LOOP
170 CLOSE #1
180 ON ERROR GOTO 2000
190 OPEN "NOSUCH.DAT" FOR INPUT AS #2
200 PRINT "Count ="; Count
210 END

1000 REM ---- fill the table
1010 RESTORE 3000
1020 FOR i = 1 TO 3
1030   READ Items(i).Nam, Items(i).Qty, Items(i).Price
1040   Count = Count + 1
1050 NEXT i
1060 RETURN

2000 PRINT "Error"; ERR; "trapped"
2010 RESUME NEXT

3000 DATA "Widget", 4, 2.5
3010 DATA "Gadget", 10, 12.75
3020 DATA "Doohickey", 1, 999.99

SUB ShowItem (it AS ItemRec)
    PRINT USING "\          \ ###  ####.##"; it.Nam; it.Qty; it.Price
END SUB

FUNCTION Total# (q%, p#)
    Total# = q% * p#
END FUNCTION
FUNCTION FNSquare (x)
    FNSquare = x * x
END FUNCTION
