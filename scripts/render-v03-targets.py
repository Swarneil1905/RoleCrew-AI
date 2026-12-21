from playwright.sync_api import sync_playwright
from PIL import Image
import io
# Renders the v0.3 target pages to .png at 1440 x 900, plus the two motion strips.
# pip install playwright pillow && python -m playwright install chromium; run from the repo root.
import os
D=os.path.join(os.path.dirname(os.path.abspath(__file__)),'..','docs','design','mockups','v0.3')+os.sep
names=['00-components','01-run','02-home','03-new-run','04-review','05-crews','06-models','07-settings','08-native']
with sync_playwright() as p:
    b=p.chromium.launch(args=['--no-sandbox','--force-device-scale-factor=1','--allow-file-access-from-files'])
    pg=b.new_page(viewport={'width':1440,'height':900})
    for n in names:
        pg.emulate_media(reduced_motion='reduce')
        pg.goto('file:///'+(D+n+'.html').replace(os.sep,'/').lstrip('/')); pg.evaluate('document.fonts.ready'); pg.wait_for_timeout(500)
        pg.screenshot(path=D+n+'.png')
    # motion strips: the connector flow at three moments
    for n,region in [('01-run',(300,167,1000,467)),('05-crews',(308,118,1120,808))]:
        pg.emulate_media(reduced_motion='no-preference')
        pg.goto('file:///'+(D+n+'.html').replace(os.sep,'/').lstrip('/')); pg.evaluate('document.fonts.ready'); pg.wait_for_timeout(300)
        frames=[]
        for t in (0,0.4,0.8):
            pg.add_style_tag(content=f'.flow,.spin{{animation-play-state:paused!important;animation-delay:-{t}s!important}}')
            pg.wait_for_timeout(100)
            frames.append(Image.open(io.BytesIO(pg.screenshot(clip={'x':region[0],'y':region[1],'width':region[2]-region[0],'height':region[3]-region[1]}))))
        w,h=frames[0].size; strip=Image.new('RGB',(w*3+32,h),(136,136,136))
        for i,f in enumerate(frames): strip.paste(f,(i*(w+16),0))
        strip.save(D+n+'-motion.png')
    b.close()
