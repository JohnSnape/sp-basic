' DEF SEG = VARSEG(array) with BSAVE / BLOAD, PEEK into an array, and a whole SCREEN 13 picture
' saved from A000 and loaded back
SCREEN 13
'$DYNAMIC
DIM spr(0 TO 129) AS INTEGER
LINE (0, 0)-(15, 15), 12, BF: CIRCLE (7, 7), 6, 15
GET (0, 0)-(15, 15), spr(0)
DEF SEG = VARSEG(spr(0))
BSAVE "SPRITE.BSV", VARPTR(spr(0)), 260
w = PEEK(0) + 256 * PEEK(1)
DEF SEG
ERASE spr
DIM spr(0 TO 129) AS INTEGER
DEF SEG = VARSEG(spr(0))
BLOAD "SPRITE.BSV", 0
DEF SEG
FOR i = 0 TO 9: PUT (30 + i * 20, 40), spr(0), PSET: NEXT
DEF SEG = &HA000
BSAVE "SCREEN.BSV", 0, 64000
DEF SEG
CLS
DEF SEG = &HA000
BLOAD "SCREEN.BSV"
DEF SEG
COLOR 14: LOCATE 15, 2: PRINT "width bits"; w
END
