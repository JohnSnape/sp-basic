ON ERROR GOTO 100
x% = 5 \ 0
PRINT "a"
y! = 1 / 0
PRINT "b"
z# = 1# / 0
PRINT "c"
m% = 5 MOD 0
PRINT "d"
END
100 PRINT "error"; ERR: RESUME NEXT
