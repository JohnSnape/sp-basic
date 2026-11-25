' ON TIMER(n) GOSUB: events fire between statements, even inside a tight loop; TIMER OFF stops them
DEFINT A-Z
ON TIMER(1) GOSUB Tick
TIMER ON
DO WHILE n < 3: LOOP
TIMER OFF
PRINT "ticks:"; n
TIMER STOP
END

Tick:
n = n + 1
PRINT "tick"; n
RETURN
