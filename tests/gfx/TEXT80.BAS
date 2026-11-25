' Text screen: colours, LOCATE, comma zones, TAB/SPC, VIEW PRINT scrolling, bottom row
CLS
COLOR 14, 1
LOCATE 2, 10: PRINT "Text screen test"
COLOR 7, 0
FOR i = 0 TO 15: COLOR i, 7 - (i MOD 8): PRINT " C"; i; : NEXT: PRINT
COLOR 7, 0
LOCATE 6, 1
FOR r = 1 TO 5: PRINT "Line"; r: NEXT
PRINT "Comma", "zones", "work", 12.5, -3
PRINT TAB(30); "tab 30"; SPC(5); "spc"
PRINT STRING$(85, "x")
VIEW PRINT 16 TO 20
FOR r = 1 TO 8: PRINT "scrolled"; r: NEXT
VIEW PRINT
LOCATE 25, 1: PRINT "bottom row";
COLOR 0, 7: LOCATE 24, 70: PRINT "inverse";
COLOR 7, 0
LOCATE 22, 1: PRINT CHR$(201); STRING$(10, 205); CHR$(187); " box chars"
END
