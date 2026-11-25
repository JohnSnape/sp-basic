' STATIC procedures and STATIC variables, ERASE, REDIM, $DYNAMIC, OPTION BASE, CLEAR,
' an include file, and RESUME NEXT inside IF and loop bodies
'$INCLUDE:'STATICS.BI'
DECLARE SUB Tally ()
DECLARE SUB Keep ()
DECLARE FUNCTION Counter% ()
DEFINT A-Z
OPTION BASE 1
DIM fixed(3)
PRINT "OPTION BASE 1:"; LBOUND(fixed); UBOUND(fixed)
PRINT INCLUDED$; Twice%(21)

FOR i = 1 TO 3: Tally: NEXT
FOR i = 1 TO 3: PRINT Counter%; : NEXT: PRINT
CALL Keep: CALL Keep

fixed(2) = 7
ERASE fixed
PRINT "static array after ERASE:"; fixed(2); UBOUND(fixed)

'$DYNAMIC
DIM dyn(5)
dyn(5) = 9
REDIM dyn(2 TO 8)
PRINT "REDIM:"; LBOUND(dyn); UBOUND(dyn); dyn(5)
ERASE dyn
ON ERROR GOTO Trap
PRINT "after ERASE:"; dyn(3)
REDIM dyn(1)
PRINT "UBOUND again:"; UBOUND(dyn)

' RESUME NEXT after an error in an IF condition goes on into the THEN branch (as QB64-PE);
' inside a loop body it continues the loop
e$ = ""
IF ASC(e$) THEN PRINT "not reached" ELSE PRINT "else not reached either"
PRINT "after IF"
total = 0
FOR k = 1 TO 3
    total = total + LEN(STR$(fixed(k - 1)))
    PRINT "k ="; k; "total ="; total
NEXT
ON ERROR GOTO 0

a = 5: s$ = "kept"
CLEAR
PRINT "after CLEAR: a ="; a; "s$ = ["; s$; "]"
END

Trap:
PRINT "trapped"; ERR
RESUME NEXT

SUB Tally STATIC
    calls = calls + 1
    sum = sum + calls * 100
    PRINT "Tally call"; calls; "sum:"; sum
END SUB

FUNCTION Counter%
    STATIC c
    c = c + 1
    Counter% = c
END FUNCTION

SUB Keep
    STATIC note$
    PRINT "note was ["; note$; "]"
    note$ = "remembered"
END SUB

FUNCTION Twice% (n)
    Twice% = n * 2
END FUNCTION
