' SCREEN 7 pages: draw on a hidden page, PCOPY it to the visible one
SCREEN 7, 0, 1, 0
CLS
LINE (0, 0)-(319, 199), 1, BF
CIRCLE (160, 100), 50, 14
PAINT (160, 100), 4, 14
COLOR 15: LOCATE 2, 2: PRINT "drawn on page 1"
PCOPY 1, 0
SCREEN 7, 0, 0, 0
LINE (10, 150)-(100, 190), 2, BF
COLOR 14: LOCATE 23, 2: PRINT "page 0 after PCOPY"
END
