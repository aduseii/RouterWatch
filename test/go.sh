pkill -9 -f RouterWatch.exe; pkill -f fake_router; pkill Xvfb; pkill openbox; sleep 2; mkdir -p /tmp/p; rm -rf /tmp/p/* /tmp/rwhome/.config/RouterWatch /tmp/req.log
[ -n "$SEED" ] && mkdir -p /tmp/rwhome/.config/RouterWatch && cp $SEED /tmp/rwhome/.config/RouterWatch/data.json
(python3 test/fake_router.py 8099 /tmp/req.log >/dev/null 2>&1 &); (Xvfb :77 -screen 0 1280x900x24 >/dev/null 2>&1 &); sleep 2; (DISPLAY=:77 openbox >/dev/null 2>&1 &); sleep 1
timeout 230 python3 test/app.py 2>&1 | tail -30; grep -v "zzzz" /tmp/rwhome/.config/RouterWatch/error.log | head -8
