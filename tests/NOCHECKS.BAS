' --no-checks (tests\NOCHECKS.flags): INTEGER and LONG arithmetic wraps around like BC without /D
' and QB64-PE, instead of stopping with Overflow
DEFINT A-Z
y = 150: y320 = y * 320
PRINT "y * 320 ="; y320
a = 32767: a = a + 1: PRINT "32767 + 1 ="; a
b = -32768: b = -b: PRINT "-(-32768) ="; b
c& = 2147483647: c& = c& + 1: PRINT "LONG max + 1 ="; c&
FOR i = 32760 TO 32767 STEP 5: PRINT i; : NEXT: PRINT
PRINT "ABS(-32768) ="; ABS(-32768 + 0)
END
