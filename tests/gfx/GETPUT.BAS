' GET and PUT: a sprite saved from the screen and put back with each action
SCREEN 13
DIM sprite(1 TO 200) AS INTEGER
LINE (0, 0)-(15, 15), 4, BF
CIRCLE (7, 7), 6, 14
GET (0, 0)-(15, 15), sprite
LINE (40, 0)-(319, 40), 9, BF
PUT (50, 10), sprite, PSET
PUT (80, 10), sprite, PRESET
PUT (110, 10), sprite, AND
PUT (140, 10), sprite, OR
PUT (170, 10), sprite, XOR
PUT (200, 10), sprite
PUT (200, 10), sprite
PUT (230, 10), sprite
COLOR 15: LOCATE 10, 2: PRINT "width bits"; sprite(1); "height"; sprite(2)
END
