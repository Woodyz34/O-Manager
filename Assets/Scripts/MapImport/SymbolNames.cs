using System;
using System.Collections.Generic;
using System.Text;

// What a symbol is called, in words the rules know (2026-12-30, Anders: a Norwegian map was read wrongly and showed strange
// letters: "stöd både med siffrorna och orden ... någon translator som kan gissa vilket språk det är").
// A map file has a number and a name for every symbol. The number comes first (SymbolRules); the name helps where the
// number is not enough. The rules read English and Swedish names, so a name in another language is translated here, once,
// when the file has been read:
//  1. letters: old files hold 8-bit letters without saying of which alphabet, and names that went through a computer with
//     another alphabet are spoilt ("StГ¤ngsel"). The reading that gives the most words that are known wins.
//  2. language: each name is compared with the words of every language; the whole file's language helps with short names.
//  3. words: the known words of the name are put into English in the same order ("Upasserbart steingjerde" = "impassable
//     stone wall"). MapSymbol.ownName keeps what the map maker wrote.
// A name nobody knows the language of is left as it is, so the number alone decides.
namespace MapImport
{
    public static class SymbolNames
    {
        class Word
        {
            public string text, english, own;   // own: as it is spelt, with its marks
            public bool start, end;     // only at the start / end of a word
        }

        class Language
        {
            public string id;
            public bool compounds;      // words are written together ("Steinmauer"): a known word may stand inside another
            public Dictionary<char, List<Word>> words = new Dictionary<char, List<Word>>();   // by first letter, longest first
        }

        // For each language: word=English, "^" only at the start of a word, "$" only at its end. Endings are left out
        // ("passierbar" is also "passierbare"). English and Swedish are here to be recognised, not to be translated.
        static readonly string[] Tables =
        {
            "en|" +
            "hide=;mask=;cover=;white=;dashed=;solid=;symbol=;logo=;impassable=;uncrossable=;passable=;crossable=;boulder=;stone=;rock=;cliff=;wall=;fence=;railing=;building=;canopy=;stairway=;stairs=;path=;footpath=;road=;track=;" +
            "vegetation=;undergrowth=;forest=;tree=;bush=;hedge=;open land=;rough=;marsh=;water=;watercourse=;lake=;pond=;well$=;spring=;stream=;ditch=;contour=;slope=;line=;index=;form=;" +
            "knoll=;depression=;pit$=;cave=;earth=;bank=;gully=;ground=;stony=;slow=;running=;walk=;fight=;small=;large=;minimum=;size=;width=;area=;feature=;prominent=;special=;boundary=;" +
            "edge=;outline=;private=;forbidden=;out-of-bounds=;out of bounds=;shall not be entered=;railway=;tram=;power line=;tower=;cairn=;ruin=;ruined=;bridge=;tunnel=;crossing=;point=;" +
            "control=;start=;finish=;course=;north=;map=;text=;legend=;paved=;gravel=;cultivated=;orchard=;vineyard=;grave=;pipeline=;fodder=;retaining=;gate=;steps=;with=;and=;or=;the=;of=;not=;black=;white=;green=;brown=;blue=;yellow=;purple=",

            "sv+|" +
            "berg i dagen=;skrent=;hög=;avlång=;gigantisk=;jätte=;vindfäll=;rotvält=;vingård=;spång=;stolp=;grus=;yta$=;minimimått=;formation=;liknande=;koja=;stuga=;blockterräng=;terräng=;erosionsfåra=;kraftledning=;människofram=;mask$=;täckande=;dölj=;stig$=;göl$=;grupp=;enskild=;triangel=;förstorad=;flera=;olika=;storlek=;symbol=;opasserbar=;oöverstiglig=;passerbar=;sten=;stor=;större=;jättestor=;block=;brant=;mur$=;stenmur=;staket=;stängsel=;räcke=;byggnad=;hus=;skärmtak=;trappa=;stig=;väg=;körväg=;gångväg=;" +
            "vegetation=;undervegetation=;skog=;träd=;buske=;häck=;öppen=;mark=;sankmark=;surdrag=;vatten=;sjö=;damm=;brunn=;källa=;bäck=;dike=;höjdkurva=;stödkurva=;hjälpkurva=;kurva=;lutningsstreck=;" +
            "punkthöjd=;höjd=;grop=;sänka=;grotta=;jordvall=;skärning=;fåra=;stenig=;löphastighet=;nedsatt=;tät=;liten=;litet=;små=;minsta=;bredd=;område=;föremål=;tydlig=;särskil=;speciell=;gräns=;" +
            "kant=;kontur=;linje=;tomtmark=;förbjud=;beträdas=;järnväg=;spårväg=;kraftledning=;torn=;röse=;ruin=;raserad=;bro$=;tunnel=;genomgång=;övergång=;punkt=;kontroll=;start=;mål$=;bana=;norrlinje=;" +
            "karta=;text=;asfalt=;belagd=;grusad=;odlad=;åker=;fruktodling=;grav=;rörledning=;foderhäck=;stödmur=;grind=;med$=;och$=;eller$=;för$=;ej$=;inte$=;svart=;vit$=;grön=;brun=;blå=;gul$=;lila=",

            // Norwegian (both kinds) and Danish
            "no+|" +
            "avstengt=closed area;stengt område=closed area;berg i dagen=bare rock;steinet grunn=stony ground;sandområde=sandy ground;bruddfelt=broken ground;fôrkrybbe=fodder rack;to nivåer=two levels;byggeplass=construction;^gravplass=graveyard;sesong=seasonally;sæson=seasonally;stiplet=dashed;stipla=dashed;heltrukk=solid;svært store master=large carrying masts;stor kraftlinje=major power line;^logo=logo;landform=landform;forstørr=enlarged;uten fast dekke=unpaved;kontrollpost=control;upasserb=impassable;upasserleg=impassable;upassabel=impassable;uoverstig=impassable;uforser=impassable;uframkom=impassable;ufremkom=impassable;impassabel=impassable;passerbar=passable;passabel=passable;passerleg=passable;" +
            "steingjerde=stone wall;steingard=stone wall;stengjerde=stone wall;stengærde=stone wall;steinmur=stone wall;støttemur=retaining wall;murkant=wall edge;^mur$=wall;mur$=wall;^muren$=wall;^vegg=wall;" +
            "gjerde=fence;^hegn=fence;hegn$=fence;rekkverk=railing;gelænder=railing;^port$=gate;grind$=gate;ødelagt=ruined;nedrast=ruined;rasert=ruined;sammenrast=ruined;falleferdig=ruined;ruin=ruin;" +
            "kampestein=gigantic boulder;gigantisk=gigantic;steinklynge=boulder cluster;steingruppe=boulder cluster;stengruppe=boulder cluster;blokkfelt=boulder field;steinur=boulder field;blokmark=boulder field;steingrunn=stony ground;steinet=stony;stenet=stony;^stein=boulder;stein$=boulder;^sten=boulder;sten$=boulder;blokk=boulder;steinbrudd=quarry;stenbrud=quarry;" +
            "^stup=cliff;stup$=cliff;skrent=rock face;klippe=cliff;^hule=cave;^høydepunkt=knoll;^punkthøyde=knoll;punkthøj=knoll;^kolle=knoll;kolle$=knoll;^haug=knoll;avlang=elongated;aflang=elongated;grop$=depression;^grop=depression;lavning=depression;forsenkning=depression;^hull=pit;^hul$=pit;" +
            "høydekurve=contour;højdekurve=contour;tellekurve=index contour;hjelpekurve=form line;hjælpekurve=form line;kurvetall=contour value;fallstrek=slope line;hældningsstreg=slope line;jordskråning=earth bank;jordskrent=earth bank;jordvoll=earth wall;jordvold=earth wall;erosjon=erosion;^fure=gully;" +
            "bygning=building;^hus=building;hus$=building;overbygg=canopy;overdekk=canopy;overdækning=canopy;halvtak=canopy;takutstikk=canopy;^trapp=stairway;trappe=stairway;undergang=underpass;tunell=tunnel;tunnel=tunnel;gjennomgang=passage;gennemgang=passage;overgang=crossing;passeringspunkt=crossing point;kryssing=crossing;^bro$=bridge;^bru$=bridge;søyle=pillar;" +
            "forbudt=out of bounds;forbode=out of bounds;sperret=closed area;sperra=closed area;avsperr=closed area;afspærr=closed area;ikke betre=out of bounds;^privat=private;hageområde=private;tomteområde=private;" +
            "kraftlinje=power line;kraftledning=power line;høyspent=power line;højspænding=power line;^kabelbane=cableway;master=pylons;^mast=mast;jernbane=railway;togspor=railway;trikk=tramway;sporvei=tramway;sporvogn=tramway;letbane=tramway;" +
            "rørledning=pipeline;røyrleidning=pipeline;tårn=tower;høyt=high;højt=high;høy =high;^høg=high;varde=cairn;^røys=cairn;brønn=well;brønd=well;^kilde=spring;^bekk=stream;bæk$=stream;grøft=ditch;vassdrag=watercourse;vannløp=watercourse;vandløb=watercourse;^vann=water;^vand=water;^vatn=water;vanndetalj=water feature;innsjø=lake;^dam$=pond;^myr=marsh;^mose$=marsh;^sump=marsh;" +
            "vegetasjon=vegetation;bevoksning=vegetation;hekk$=hedge;^hekk=hedge;^hæk=hedge;vindfall=windfall;vindfælde=windfall;rotvelt=root stock;rodvælter=root stock;^skog=forest;^skov=forest;enkelttre=tree;^tre$=tree;busk=bush;dyrkamark=cultivated land;dyrket=cultivated;åpent=open;åben=open;^åpne=open;^barmark=open land;^mark=ground;frukthage=orchard;vingård=vineyard;nedsatt=slow;løpbar=running;løbbar=running;tett=dense;én retning=one direction;en retning=one direction;ei retning=one direction;" +
            "fast dekke=paved area;fast belægning=paved area;asfalt=paved;grus=gravel;fotavtrykk=footprint;^vei$=road;vei$=road;veg$=road;^vej=road;vej$=road;motorvei=motorway;kjerrevei=vehicle track;^stien=path;sti$=path;fortau=footpath;fotturist=footpath;" +
            "^stor$=large;^store=large;^større$=larger;^svært=very;^veldig=very;^liten=small;^lita=small;^lite$=small;^små=small;^lille=small;minimal=minimum;minst=minimum;størrelse=size;bredde=width;område=area;detalj=feature;fremtredende=prominent;framtredende=prominent;menneskeskapt=man-made;menneskeskabt=man-made;tydelig=distinct;utydelig=indistinct;grense=boundary;kontur=edge outline;^kant=edge;linje=line;" +
            "^post$=control;løype=course;veivalg=route;ikke$=not;^ikkje=not;^og$=and;^eller=or;^med$=with;^av$=of;tegnforklaring=legend;klubbmerke=logo;nordpil=north;flernivå=multi-level;flere nivå=multi-level;hvit=white;^sort$=black;grønn=green;^gul$=yellow",

            "de+|" +
            "saison=seasonally;sehr große masten=large carrying masts;kontrollposten=control;verpflegungsposten=refreshment point;posten=control;^logo=logo;unbefestigt=unpaved;kante=edge;vergrößert=enlarged;größer=larger;geländeform=landform;außerhalb=outside;unpassier=impassable;unüberwind=impassable;unüberquer=impassable;unüberschreit=impassable;undurchdring=impassable;undurchquer=impassable;unüberstei=impassable;unpassierbar=impassable;nicht passier=impassable;nicht überquer=impassable;nicht überschreit=impassable;passierbar=passable;überquerbar=passable;" +
            "steinmauer=stone wall;stützmauer=retaining wall;stützwand=retaining wall;mauer=wall;^wand$=wall;zaun=fence;geländer=railing;^tor$=gate;verfallen=ruined;zerfallen=ruined;eingestürzt=ruined;zerstört=ruined;ruine=ruin;" +
            "sehr großer stein=gigantic boulder;riesig=gigantic;gigantisch=gigantic;felsblock=boulder;steinblock=boulder;steingruppe=boulder cluster;blockgruppe=boulder cluster;blockfeld=boulder field;steinig=stony;felspfeiler=rock pillar;pfeiler=pillar;säule=pillar;grenz- oder gedenkstein=cairn;gedenkstein=cairn;grenzstein=cairn;steinmann=cairn;denkmal=cairn;steinbruch=quarry;^stein$=boulder;^steine$=boulder;stein$=boulder;^block$=boulder;" +
            "felswand=cliff;^fels=rock;höhle=cave;felsloch=rocky pit;kuppe=knoll;hügel=knoll;länglich=elongated;senke=depression;mulde=depression;grube=pit;^loch$=pit;höhenkurve=contour;höhenlinie=contour;zählkurve=index contour;zähllinie=index contour;hilfshöhen=form line contour;fallstrich=slope line;erdböschung=earth bank;böschung=earth bank;erdwall=earth wall;^wall$=earth wall;erosion=erosion;rinne=gully;graben=ditch;" +
            "gebäude=building;^haus$=building;hütte$=building;überdach=canopy;vordach=canopy;^dach$=canopy;durchfahrt=canopy;treppe=stairway;^stufen=stairway;unterführung=underpass;tunnel=tunnel;durchgang=passage crossing;übergang=crossing;^brücke=bridge;steg$=bridge;" +
            "verboten=out of bounds;sperrgebiet=out of bounds;sperrzone=out of bounds;gesperrt=closed area;^sperr=closed area;betreten=enter;nicht betret=out of bounds;^privat=private;siedlung=settlement;^garten=private garden;abgeschlossen=closed area;" +
            "überlandleitung=major power line;hochspannung=major power line;stromleitung=power line;freileitung=power line;elektrische leitung=power line;seilbahn=cableway;skilift=skilift;masten=pylons;^mast$=mast;straßenbahn=tramway;eisenbahn=railway;bahngleis=railway;bahnlinie=railway;^gleis=railway;pipeline=pipeline;rohrleitung=pipeline;" +
            "turm$=tower;hochsitz=small tower;^hoher=high;^hohe$=high;^hohes=high;brunnen=well;quelle=spring;^bach=stream;bach$=stream;wasserlauf=watercourse;gewässer=water;wasser=water;^see$=lake;teich=pond;sumpf=marsh;^moor=marsh;futterkrippe=fodder rack;" +
            "vegetation=vegetation;bewuchs=vegetation;unterholz=undergrowth;dickicht=thicket;hecke$=hedge;windwurf=windfall;windbruch=windfall;umgestürzter baum=fallen tree;wurzelstock=root stock;wurzelstrunk=root stock;^wald=forest;wald$=forest;baum=tree;busch$=bush;strauch=bush;kulturland=cultivated land;^acker=cultivated land;offenes=open;^wiese=open land;obstgarten=orchard;weinberg=vineyard;belaufbar=runnable;laufbehinderung=slow running;boden$=ground;in einer richtung=in one direction;eine richtung=one direction;schneise=ride;" +
            "befestigt=paved;asphalt=paved;gepflastert=paved;^kies=gravel;schotter=gravel;grundriss=footprint;grundfläche=footprint;^straße=road;straße$=road;fahrweg=road;feldweg=vehicle track;fußweg=footpath;^weg$=path;^pfad=path;pfad$=path;autobahn=motorway;" +
            "^groß=large;^klein=small;^sehr$=very;mindest=minimum;minimal=minimum;^größe=size;breite=width;^fläche=area;fläche$=area;gebiet$=area;objekt$=feature;markant=prominent;besondere=special;deutlich=distinct;undeutlich=indistinct;^grenze=boundary;begrenzung=boundary edge;umriss=outline;^rand$=edge;^rand=edge;^linie=line;linie$=line;" +
            "^posten=control;^bahn$=course;^route=route;^ziel=finish;^nicht$=not;^und$=and;^oder$=or;^mit$=with;^für$=for;legende=legend;vereinslogo=logo;mehrere ebenen=multi-level;mehrstöckig=multi-level;^weiß=white;schwarz=black;^grün=green;^braun=brown;^blau=blue;^gelb=yellow;violett=purple",

            "nl+|" +
            "seizoen=seasonally;onpasseer=impassable;ondoordring=impassable;onoverschrijd=impassable;onoverkom=impassable;niet passeer=impassable;niet oversteek=impassable;passeerbaar=passable;oversteekbaar=passable;" +
            "stenen muur=stone wall;keermuur=retaining wall;steunmuur=retaining wall;muur=wall;^hek$=fence;^hekwerk=fence;hek$=fence;omheining=fence;afrastering=fence;leuning=railing;^poort=gate;vervallen=ruined;ingestort=ruined;ruïne=ruin;" +
            "reuzen=gigantic;gigantisch=gigantic;rotsblok=boulder;steengroep=boulder cluster;groep stenen=boulder cluster;blokkenveld=boulder field;stenig=stony;steengroeve=quarry;^steen$=boulder;^kei$=boulder;rotswand=cliff;^klif=cliff;^rots=rock;^grot$=cave;heuveltje=knoll;^heuvel=knoll;langwerpig=elongated;laagte=depression;^kuil=pit;^gat$=pit;" +
            "hoogtelijn=contour;vormlijn=form line;dalzijde=slope line;hellingstreepje=slope line;aarden wal=earth wall;steilrand=earth bank;^geul=gully;gebouw=building;^huis$=building;overkapping=canopy;luifel=canopy;^trap$=stairway;^trappen=stairway;onderdoorgang=underpass;tunnel=tunnel;doorgang=passage crossing;oversteekpunt=crossing point;^brug=bridge;^pilaar=pillar;" +
            "verboden=out of bounds;niet betreden=out of bounds;afgesloten=closed area;^privé=private;particulier=private;hoogspanning=major power line;elektriciteitsleiding=power line;^masten=pylons;spoorweg=railway;spoorlijn=railway;^tram=tramway;pijpleiding=pipeline;" +
            "toren$=tower;^hoge$=high;^hoog=high;^put$=well;^bron$=spring;^beek=stream;waterloop=watercourse;^sloot=ditch;^water=water;^meer$=lake;^vijver=pond;moeras=marsh;vegetatie=vegetation;^heg$=hedge;^haag=hedge;omgevallen boom=fallen tree;wortelkluit=root stock;^bos$=forest;^boom=tree;^struik=bush;^akker=cultivated land;^open$=open;^terrein=land;boomgaard=orchard;wijngaard=vineyard;één richting=one direction;" +
            "verhard=paved;^asfalt=paved;^grind$=gravel;^weg$=road;^fietspad=cycle path;voetpad=footpath;^pad$=path;pad$=path;^grote$=large;^groot=large;^kleine$=small;^klein$=small;^gebied=area;gebied$=area;^opvallend=prominent;^grens=boundary;^omtrek=outline;^lijn=line;^niet$=not;^en$=and;^of$=or;^met$=with;legenda=legend;meerdere niveaus=multi-level;^zwart=black;^wit$=white;^groen=green;^bruin=brown;^geel=yellow",

            "fi+|" +
            "kausittain=seasonally;suuret pylväät=large carrying masts;suuri sähkölinja=major power line;ylityskiel=out of bounds;^logo=logo;suurennettu=enlarged;ylipääsemät=impassable;läpipääsemät=impassable;ylittämät=impassable;kulkukelvot=impassable;ei ylitettäv=impassable;ylitettäv=passable;ylipääsevä=passable;" +
            "kiviaita=stone wall;kivimuuri=stone wall;tukimuuri=retaining wall;pengermuuri=retaining wall;vain toisesta suunnasta=retaining;muuri=wall;seinä=wall;^aita=fence;aita$=fence;kaide=railing;portti=gate;sortunut=ruined;epäselvä kiviaita=ruined stone wall;epäselvä aita=ruined fence;epäselvä muuri=ruined wall;raunio=ruin;" +
            "jättimäi=gigantic;jättiläis=gigantic;siirtolohkare=gigantic boulder;kiviryhmä=boulder cluster;louhikko=boulder field;lohkareikko=boulder field;kivikko=stony ground;kivinen=stony;louhos=quarry;lohkare=boulder;^kivi=boulder;jyrkänne=cliff;^kallio=rock;luola=cave;kumpare=knoll;kumpu=knoll;pitkulai=elongated;pitkänomai=elongated;suppa=depression;painanne=depression;kuoppa=pit;^monttu=pit;" +
            "korkeuskäyrä=contour;johtokäyrä=index contour;apukäyrä=form line;rinneviiva=slope line;viettoviiva=slope line;maavalli=earth wall;irtomaarinne=earth bank;^penger=earth bank;^ura$=gully;^uoma=gully;rakennus=building;^talo$=building;katos=canopy;katettu=canopy;portaat=stairway;portaikko=stairway;^rappuset=stairway;alikulku=underpass;tunneli=tunnel;kulkuaukko=crossing point passage;ylityspaikka=crossing point;^silta=bridge;pilari=pillar;" +
            "kielletty=out of bounds;pääsy kielletty=out of bounds;^pihamaa=private;piha-alue=private;^piha=private;suljettu=closed area;yksityis=private;voimalinja=power line;voimansiirto=power line;sähkölinja=power line;suurjännite=major power line;köysirata=cableway;pylväät=pylons;pylväs=mast;raitiotie=tramway;ratikka=tramway;rautatie=railway;putkijohto=pipeline;putki=pipeline;" +
            "torni=tower;korkea=high;rajapyykki=cairn;^kiviröykkiö=cairn;kaivo=well;lähde=spring;^puro=stream;vesistö=water;vesi=water;^oja$=ditch;^järvi=lake;lampi=pond;^suo$=marsh;^suon$=marsh;soistuma=indistinct marsh;kasvillisuus=vegetation;aluskasvillisuus=undergrowth;pensasai=hedge;^pensas=bush;tuulenkaato=windfall;kaatunut puu=fallen tree;juurakko=root stock;metsä=forest;^puu$=tree;pelto=cultivated land;viljelty=cultivated;avoin=open;hedelmätarha=orchard;viinitarha=vineyard;yhteensuuntaan=one direction;yhteen suuntaan=one direction;kulkuinen=running;hidas=slow;" +
            "kovapintai=paved;päällystet=paved;asfaltti=paved;^sora=gravel;maastomitta=footprint;ajotie=road;ajoura=vehicle track;^tie$=road;tie$=road;^polku=path;polku$=path;kävelytie=footpath;^suur=large;^pien=small;^erittäin=very;minimi=minimum;^koko$=size;leveys=width;^alue=area;kohde=feature;huomattava=prominent;selvä=distinct;epäselvä=indistinct;erottuva=distinct;^raja=boundary;^reuna=edge;ääriviiva=outline;viiva=line;linja=line;" +
            "^rasti=control;^rata$=course;^ei$=not;^ja$=and;^tai$=or;^seura=club;merkkien selit=legend;monitaso=multi-level;musta=black;valkoinen=white;vihreä=green;ruskea=brown;sininen=blue;keltainen=yellow",

            "et+|" +
            "ületamatu=impassable;läbimatu=impassable;läbipääsmatu=impassable;ületatav=passable;läbitav=passable;kiviaed=stone wall;tugimüür=retaining wall;^müür=wall;müür$=wall;^aed$=fence;^tara=fence;^piire=fence;lagunenud=ruined;varemed=ruin;" +
            "hiiglaslik=gigantic;rahnude=boulder;kivirühm=boulder cluster;kivikülv=boulder field;kivine=stony;karjäär=quarry;^rahn=boulder;^kivi=boulder;kaljujärsak=cliff;järsak=cliff;^kalju=rock;koobas=cave;^küngas=knoll;kungas=knoll;piklik=elongated;^lohk=depression;^auk$=pit;horisontaal=contour;kallakukriips=slope line;hoone=building;^maja=building;varjualune=canopy;katus=canopy;trepp=stairway;tunnel=tunnel;^läbipääs=passage crossing;^sild=bridge;" +
            "keelatud=out of bounds;suletud=closed area;eramaa=private;^õu=private;kõrgepinge=major power line;elektriliin=power line;trammi=tramway;raudtee=railway;torujuhe=pipeline;^torn=tower;torn$=tower;^kõrge=high;^kaev=well;^allikas=spring;^oja=stream;^kraav=ditch;^vesi=water;^järv=lake;^tiik=pond;^soo$=marsh;taimestik=vegetation;^hekk=hedge;tuulemurd=windfall;^mets=forest;^puu$=tree;^põõsas=bush;^põld=cultivated land;^avatud=open;^lage=open;ühes suunas=one direction;" +
            "kõvakattega=paved;^kruus=gravel;^tee$=road;^rada=path;^jalgrada=path;^suur=large;^väike=small;^ala$=area;^piir=boundary;^joon=line;^ja$=and;^või$=or;^legend=legend;^must$=black;^valge=white;^roheline=green;^pruun=brown;^sinine=blue;^kollane=yellow",

            "fr|" +
            "saison=seasonally;grands pylones=large carrying masts;grands pylônes=large carrying masts;groupe de grands blocs=boulder cluster;zone de bloc=boulder field;bord$=edge;logo=logo;infranchissable=impassable;impénétrable=impassable;impraticable=impassable;intraversable=impassable;non franchissable=impassable;franchissable=passable;mur de pierre=stone wall;mur en pierre=stone wall;muret=stone wall;mur de sout=retaining wall;soutènement=retaining;mur$=wall;murs$=wall;clôture=fence;grillage=fence;barrière=fence;rambarde=railing;garde-corps=railing;portail=gate;en ruine=ruined;effondr=ruined;ruine=ruin;" +
            "gigantesque=gigantic;géant=gigantic;groupe de blocs=boulder cluster;groupe de rochers=boulder cluster;zone de blocs=boulder field;zone rocheuse=boulder field;champ de blocs=boulder field;chaos=boulder field;pierreu=stony;caillouteu=stony;carrière=quarry;bloc rocheux=boulder;blocs rocheux=boulder;bloc$=boulder;blocs$=boulder;rocher=boulder;falaise=cliff;grotte=cave;butte=knoll;tertre=knoll;allongé=elongated;dépression=depression;trou=pit;fosse$=pit;" +
            "courbe de niveau=contour;courbe maîtresse=index contour;courbe de forme=form line;courbe=contour;cote$=contour value;tiret de pente=slope line;tirets de pente=slope line;talus=earth bank;levée de terre=earth wall;ravin=gully;bâtiment=building;maison=building;passage couvert=canopy;auvent=canopy;préau=canopy;escalier=stairway;marches=stairway;passage souterrain=underpass;passage inférieur=underpass;tunnel=tunnel;point de passage=crossing point;passage=passage;pont$=bridge;passerelle=bridge;pilier=pillar;colonne=pillar;" +
            "interdit=out of bounds;hors limite=out of bounds;fermé=closed area;privé=private;propriété=private;haute tension=major power line;ligne électrique=power line;téléphérique=cableway;pylône=pylon;pylone=pylon;tramway=tramway;chemin de fer=railway;voie ferrée=railway;conduite=pipeline;canalisation=pipeline;oléoduc=pipeline;" +
            "tour$=tower;mirador=tower;haute$=high;haut$=high;de grande hauteur=high;borne=cairn;cairn=cairn;puits=well;source=spring;ruisseau=stream;cours d'eau=watercourse;fossé=ditch;eau$=water;d'eau=water;lac$=lake;étang=pond;mare$=pond;marais=marsh;marécage=marsh;végétation=vegetation;sous-bois=undergrowth;haie$=hedge;haies$=hedge;chablis=windfall;arbre tombé=fallen tree;souche=root stock;forêt=forest;bois$=forest;arbre=tree;buisson=bush;terrain cultivé=cultivated land;culture=cultivated land;terrain=ground;sol$=ground;découvert=open;dégagé=open;verger=orchard;vigne=vineyard;une direction=one direction;un sens=one direction;course ralentie=slow running;course$=running;" +
            "pavée=paved;revêtu=paved;goudronn=paved;bitum=paved;gravier=gravel;emprise=footprint;empreinte=footprint;route=road;autoroute=motorway;chemin=path;sentier=path;sente$=path;piste$=track;grand$=large;grande$=large;gros$=large;petit=small;très$=very;taille=size;minimum=minimum;largeur=width;zone$=area;surface=area;élément=feature;particulier=special;caractéristique=prominent;distinct=distinct;limite=boundary;bordure=edge;contour=outline;ligne$=line;ligne=line;" +
            "poste$=control;circuit=course;ne pas$=not;non$=not;et$=and;ou$=or;avec$=with;de$=of;du$=of;la$=the;le$=the;pour$=for;légende=legend;plusieurs niveaux=multi-level;multi-niveau=multi-level;noir=black;blanc=white;vert$=green;verte$=green;brun=brown;marron=brown;bleu=blue;jaune=yellow",

            "it|" +
            "stagional=seasonally;gruppo di=cluster;logo=logo;non pavimentat=unpaved;non attraversab=impassable;non superab=impassable;non valicab=impassable;non percorrib=impassable;invalicab=impassable;insuperab=impassable;insormontab=impassable;impenetrab=impassable;impraticab=impassable;attraversab=passable;superabile=passable;valicabile=passable;muro di pietra=stone wall;muro a secco=stone wall;muro di sostegno=retaining wall;muro di contenimento=retaining wall;muretto=stone wall;muro$=wall;muri$=wall;recinzion=fence;recinto=fence;staccionata=fence;steccato=fence;ringhiera=railing;cancell=gate;in rovina=ruined;diroccat=ruined;crollat=ruined;rovina$=ruin;rudere=ruin;" +
            "enorme=gigantic;gigante=gigantic;gruppo di sassi=boulder cluster;gruppo di massi=boulder cluster;pietraia=boulder field;campo di massi=boulder field;sassos=stony;pietros=stony;cava$=quarry;sasso=boulder;sassi=boulder;masso$=boulder;massi$=boulder;roccia=rock;rocci=rock;parete=cliff;dirupo=cliff;grotta=cave;caverna=cave;cucuzzolo=knoll;collinetta=knoll;poggio=knoll;allungat=elongated;depression=depression;avvallamento=depression;buca$=pit;buche$=pit;fossa$=pit;" +
            "curva di livello=contour;curva direttrice=index contour;curva ausiliaria=form line;trattino di pendenza=slope line;scarpata=earth bank;argine=earth wall;terrapieno=earth wall;solco=gully;edificio=building;casa$=building;fabbricato=building;tettoia=canopy;pensilina=canopy;porticat=canopy;portico=canopy;scala$=stairway;scale$=stairway;scalinat=stairway;scalett=stairway;gradin=stairway;sottopass=underpass;tunnel=tunnel;galleria=tunnel;punto di attraversamento=crossing point;passaggio=passage;ponte$=bridge;pilastr=pillar;colonna=pillar;" +
            "vietat=out of bounds;proibit=out of bounds;interdett=out of bounds;chiusa$=closed area;chiuso$=closed area;privat=private;alta tensione=major power line;linea elettrica=power line;elettrodotto=power line;funivia=cableway;tralicci=pylons;pilone=pylon;tram$=tramway;tranvia=tramway;ferrovia=railway;binari=railway;conduttura=pipeline;tubazion=pipeline;" +
            "torre$=tower;alta$=high;alto$=high;ometto=cairn;cippo=cairn;pozzo=well;sorgente=spring;ruscello=stream;torrente=stream;corso d'acqua=watercourse;fosso=ditch;acqua=water;d'acqua=water;lago=lake;stagno=pond;palude=marsh;vegetazione=vegetation;sottobosco=undergrowth;siepe=hedge;albero caduto=fallen tree;alberi abbattuti=windfall;ceppaia=root stock;bosco=forest;foresta=forest;albero=tree;cespuglio=bush;campi coltivati=cultivated land;coltivat=cultivated;terreno=ground;aperto=open;frutteto=orchard;vigneto=vineyard;una direzione=one direction;corsa lenta=slow running;corsa=running;" +
            "pavimentat=paved;asfalt=paved;ghiaia=gravel;sterrat=gravel;ingombro=footprint;impronta=footprint;strada=road;autostrada=motorway;sentiero=path;viottolo=path;grande=large;piccol=small;molto$=very;minim=minimum;dimension=size;larghezza=width;area$=area;oggetto=feature;particolare=special;evidente=prominent;confine=boundary;limite=boundary;bordo=edge;contorno=outline;linea=line;" +
            "lanterna=control;percorso=course;non$=not;e$=and;o$=or;con$=with;di$=of;per$=for;legenda=legend;multilivello=multi-level;più livelli=multi-level;nero=black;bianco=white;verde=green;marrone=brown;blu$=blue;giallo=yellow",

            "es|" +
            "estacional=seasonally;temporad=seasonally;grandes mástiles=large carrying masts;agrupamiento=boulder cluster;no se debe entrar=out of bounds;fuera de los límites=out of bounds;logo=logo;no pavimentad=unpaved;ampliad=enlarged;infranqueable=impassable;no franqueable=impassable;no vadeable=impassable;no transitable=impassable;intransitable=impassable;impenetrable=impassable;insuperable=impassable;no atravesable=impassable;franqueable=passable;transitable=passable;vadeable=passable;muro de piedra=stone wall;muro de contención=retaining wall;contención=retaining;muro$=wall;muros$=wall;pared$=wall;tapia$=wall;valla=fence;cerca$=fence;alambrada=fence;verja=fence;barandilla=railing;puerta=gate;cancela=gate;en ruinas=ruined;derruid=ruined;ruina=ruin;" +
            "gigante=gigantic;peñón=gigantic boulder;grupo de peñ=boulder cluster;grupo de roca=boulder cluster;grupo de boulder=boulder cluster;agrupamiento=cluster;peñascal=boulder field;campo de boulder=boulder field;campo de peñ=boulder field;campo de roca=boulder field;pedregos=stony;cantera=quarry;peñasco=boulder;peña=large boulder;roca$=boulder;rocas$=boulder;piedra=boulder;cortado=cliff;precipicio=cliff;acantilado=cliff;cueva=cave;colina=knoll;montículo=knoll;loma$=knoll;alargad=elongated;depresión=depression;hoyo=pit;agujero=pit;" +
            "curva de nivel=contour;curva maestra=index contour;curva auxiliar=form line;línea de pendiente=slope line;terraplén=earth bank;talud=earth bank;muro de tierra=earth wall;vaguada=gully;zanja=ditch;edific=building;casa$=building;cubierta=canopy;marquesina=canopy;techado=canopy;porche=canopy;escalera=stairway;escalones=stairway;paso subterráneo=underpass;túnel=tunnel;punto de paso=crossing point;punto de cruce=crossing point;paso$=passage;puente=bridge;pilar=pillar;columna=pillar;" +
            "prohibid=out of bounds;no se puede entrar=out of bounds;no entrar=out of bounds;cerrad=closed area;privad=private;alta tensión=major power line;tendido eléctrico principal=major power line;tendido eléctrico=power line;línea eléctrica=power line;teleférico=cableway;telesquí=skilift;mástiles=pylons;tranvía=tramway;vía férrea=railway;ferrocarril=railway;tubería=pipeline;" +
            "torre=tower;alta$=high;alto$=high;hito$=cairn;mojón=cairn;pozo=well;fuente=spring;manantial=spring;arroyo=stream;curso de agua=watercourse;acequia=ditch;agua$=water;lago=lake;charca=pond;balsa=pond;humedal=marsh;pantano=marsh;marisma=marsh;vegetación=vegetation;maleza=undergrowth;sotobosque=undergrowth;seto$=hedge;árbol caído=fallen tree;tocón=root stock;bosque=forest;árbol=tree;arbusto=bush;campo de cultivo=cultivated land;cultivad=cultivated;suelo=ground;terreno=ground;abiert=open;huerto=orchard;frutal=orchard;viñedo=vineyard;una dirección=one direction;carrera lenta=slow running;carrera=running;" +
            "pavimentad=paved;asfalt=paved;grava$=gravel;huella=footprint;carretera=road;pista$=road;autopista=motorway;camino=path;sendero=path;senda$=path;principal=major;grande=large;pequeñ=small;muy$=very;mínim=minimum;tamaño=size;anchura=width;área=area;zona$=area;elemento=feature;característica=feature;destacad=prominent;prominente=prominent;límite=boundary;borde$=edge;contorno=outline;línea=line;lineal=line;" +
            "baliza=control;recorrido=course;no$=not;y$=and;o$=or;con$=with;de$=of;del$=of;la$=the;el$=the;para$=for;leyenda=legend;varios niveles=multi-level;multinivel=multi-level;negro=black;blanco=white;verde=green;marrón=brown;azul=blue;amarillo=yellow",

            "pt|" +
            "sazonal=seasonally;monte de pedra=boulder cluster;agrupamento=boulder cluster;fora dos limites=out of bounds;montículo=knoll;logo=logo;intransponív=impassable;intransitáv=impassable;impenetráv=impassable;não transponív=impassable;não transitáv=impassable;transponív=passable;transitáv=passable;muro de pedra=stone wall;muro de suporte=retaining wall;muro de contenção=retaining wall;muro$=wall;muros$=wall;parede=wall;vedação=fence;cerca$=fence;gradeamento=fence;corrimão=railing;portão=gate;em ruína=ruined;arruinad=ruined;ruína=ruin;" +
            "gigante=gigantic;monte de pedras=boulder cluster;grupo de pedras=boulder cluster;área de pedras=boulder field;campo de pedras=boulder field;pedregos=stony;pedreira=quarry;pedra=boulder;rocha=boulder;falésia=cliff;penhasco=cliff;gruta=cave;caverna=cave;cota$=knoll;colina=knoll;alongad=elongated;depressão=depression;buraco=pit;fosso=pit;" +
            "curva de nível=contour;curva mestra=index contour;linha de declive=slope line;talude=earth bank;muro de terra=earth wall;ravina=gully;edifício=building;casa$=building;construção=building;cobertura=canopy;alpendre=canopy;telheiro=canopy;escada=stairway;degraus=stairway;passagem inferior=underpass;túnel=tunnel;ponto de passagem=crossing point;passagem=passage;ponte$=bridge;pilar=pillar;" +
            "proibid=out of bounds;interdit=out of bounds;fechad=closed area;privad=private;alta tensão=major power line;linha elétrica=power line;linha eléctrica=power line;teleférico=cableway;postes=pylons;elétrico$=tramway;bonde$=tramway;caminho de ferro=railway;ferrovia=railway;linha férrea=railway;tubagem=pipeline;conduta=pipeline;" +
            "torre=tower;alta$=high;alto$=high;marco$=cairn;poço=well;nascente=spring;ribeiro=stream;riacho=stream;curso de água=watercourse;vala$=ditch;água=water;lago=lake;charco=pond;pântano=marsh;vegetação=vegetation;sebe$=hedge;árvore caída=fallen tree;raiz=root stock;floresta=forest;árvore=tree;arbusto=bush;terreno cultivado=cultivated land;cultivad=cultivated;terreno=ground;abert=open;pomar=orchard;vinha$=vineyard;uma direção=one direction;uma direcção=one direction;corrida lenta=slow running;corrida=running;" +
            "paviment=paved;asfalt=paved;gravilha=gravel;cascalho=gravel;estrada=road;caminho=path;trilho=path;carreiro=path;grande=large;pequen=small;muito$=very;mínim=minimum;tamanho=size;largura=width;área=area;zona$=area;elemento=feature;proeminente=prominent;limite=boundary;contorno=outline;linha=line;não$=not;e$=and;ou$=or;com$=with;de$=of;do$=of;da$=of;legenda=legend;vários níveis=multi-level;preto=black;branco=white;verde=green;castanho=brown;azul=blue;amarelo=yellow",

            // Czech and Slovak
            "cs|" +
            "sezónn=seasonally;sezónne=seasonally;velké nosné sloupy=large carrying masts;nezpevněn=unpaved;logo=logo;zvětšen=enlarged;nepřekonateln=impassable;neprekonateľn=impassable;neprekonateln=impassable;neschůdn=impassable;neschodn=impassable;neprůchod=impassable;nepriechod=impassable;neprostup=impassable;překonateln=passable;prekonateľn=passable;schůdn=passable;schodn=passable;průchodn=passable;kamenná zeď=stone wall;kamenná zídka=stone wall;kamenný múr=stone wall;opěrná zeď=retaining wall;oporný múr=retaining wall;opěrn=retaining;zeď$=wall;zdi$=wall;zídka=wall;múr$=wall;živý plot=hedge;plot$=fence;oplocení=fence;oplotenie=fence;zábradlí=railing;zábradlie=railing;brána=gate;branka=gate;rozpadl=ruined;rozpadnut=ruined;zbořen=ruined;zřícenina=ruin;zrúcanina=ruin;ruina=ruin;" +
            "obrovsk=gigantic;obří=gigantic;shluk balvan=boulder cluster;skupina balvan=boulder cluster;skupina kamen=boulder cluster;balvanové pole=boulder field;kamenné pole=boulder field;suť=boulder field;kamenit=stony;lom$=quarry;balvan=boulder;kámen=boulder;kameň=boulder;kameny=boulder;sráz=cliff;zráz=cliff;skála=rock;skaln=rock;jeskyně=cave;jaskyňa=cave;kupka=knoll;kopeček=knoll;kupa$=knoll;protáhl=elongated;pretiahnut=elongated;podlouhl=elongated;prohlubeň=depression;priehlbina=depression;jáma=pit;jama$=pit;díra=pit;" +
            "vrstevnice=contour;vrstevnica=contour;zesílená vrstevnice=index contour;pomocná vrstevnice=form line;spádnice=slope line;spádovka=slope line;hliněný sráz=earth bank;hliněný val=earth wall;val$=earth wall;rýha=gully;rokle=gully;příkop=ditch;budova=building;dům$=building;chata$=building;zastřešení=canopy;zastřešen=canopy;přístřešek=canopy;prístrešok=canopy;podloubí=canopy;schodiště=stairway;schodisko=stairway;schody=stairway;podchod=underpass;podjezd=underpass;tunel=tunnel;průchod=passage crossing;priechod=passage crossing;přechod=crossing;most$=bridge;lávka=bridge;sloup=pillar;stĺp=pillar;" +
            "nepřístupn=out of bounds;neprístupn=out of bounds;zákaz=out of bounds;zakázan=out of bounds;uzavřen=closed area;uzavret=closed area;soukrom=private;súkrom=private;zahrada=private garden;hlavní elektrické vedení=major power line;vysoké napětí=major power line;elektrické vedení=power line;elektrick=power line;lanovka=cableway;nosné sloupy=pylons;stožár=pylon;tramvaj=tramway;električka=tramway;železnic=railway;železničn=railway;kolej=railway;potrubí=pipeline;potrubie=pipeline;" +
            "věž=tower;veža=tower;posed=small tower;krmelec=fodder rack;vysok=high;mohyla=cairn;hraniční kámen=cairn;pomník=cairn;studna=well;studňa=well;pramen=spring;prameň=spring;potok=stream;vodní tok=watercourse;vodný tok=watercourse;vodní=water;vodný=water;voda=water;vodn=water;jezero=lake;jazero=lake;rybník=pond;bažina=marsh;močál=marsh;močiar=marsh;vegetace=vegetation;vegetácia=vegetation;porost=vegetation;podrost=undergrowth;křoví=bush;keř$=bush;vývrat=root stock;polom=windfall;padlý strom=fallen tree;les$=forest;lesa$=forest;strom=tree;obdělávan=cultivated;pole$=field;půda=land;povrch=ground;otevřen=open;otvoren=open;louka=open land;sad$=orchard;vinice=vineyard;jednom směru=one direction;jednom smere=one direction;pomalý běh=slow running;běh$=running;" +
            "zpevněn=paved;spevnen=paved;dlážděn=paved;asfalt=paved;štěrk=gravel;stopa=footprint;půdorys=footprint;silnic=road;silničk=road;cesta=path;pěšina=path;chodník=footpath;velk=large;veľk=large;mal=small;velmi=very;minimální=minimum;minimálna=minimum;velikost=size;šířka=width;oblast=area;plocha=area;objekt=feature;výrazn=prominent;význačn=prominent;zřeteln=distinct;hranice=boundary;okraj=edge;obrys=outline;linie=line;čára=line;liniov=line;těleso=body;" +
            "kontrol=control;trať=course;ne$=not;a$=and;nebo$=or;alebo$=or;s$=with;se$=with;na$=on;pro$=for;legenda=legend;více úrovní=multi-level;víceúrovň=multi-level;bílá=white;černá=black;zelená=green;hnědá=brown;modrá=blue;žlutá=yellow",

            "pl|" +
            "sezonow=seasonally;okresow=seasonally;duże słupy=large carrying masts;uniemożliwiająca bieganie=fight;nieutwardzon=unpaved;logo=logo;powiększon=enlarged;nie do przejścia=impassable;nieprzekraczaln=impassable;nieprzebyt=impassable;nieprzechodn=impassable;nieprzejezdn=impassable;nie do pokonania=impassable;do przejścia=passable;przekraczaln=passable;przechodn=passable;kamienny mur=stone wall;mur kamienny=stone wall;murek=wall;ściana oporowa=retaining wall;mur oporowy=retaining wall;ściana skalna=cliff;oporow=retaining;mur$=wall;muru$=wall;ściana=wall;ogrodzeni=fence;płot=fence;siatka=fence;bariera=railing;barierka=railing;poręcz=railing;brama=gate;furtka=gate;zrujnowan=ruined;zniszczon=ruined;ruina=ruin;ruiny=ruin;" +
            "gigantyczn=gigantic;ogromn=gigantic;skupisko głaz=boulder cluster;grupa głaz=boulder cluster;grupa kamieni=boulder cluster;pole głazów=boulder field;rumowisko=boulder field;kamienist=stony;kamieniołom=quarry;kamień graniczny=cairn;głaz=boulder;kamień=boulder;kamienie=boulder;urwisko=cliff;skarpa=earth bank;skała=rock;skaln=rock;jaskinia=cave;grota=cave;kopczyk=knoll;kopiec=knoll;pagór=knoll;podłużn=elongated;zagłębieni=depression;obniżenie=depression;dół$=pit;dołek=pit;jama$=pit;" +
            "warstwica=contour;poziomica=contour;pogrubiona=index;pomocnicza=form line;kreska spadu=slope line;wał ziemny=earth wall;wał$=earth wall;wąwóz=gully;rów$=ditch;budynek=building;dom$=building;zadaszeni=canopy;wiata=canopy;daszek=canopy;schody=stairway;schodki=stairway;przejście podziemne=underpass;tunel=tunnel;punkt przejścia=crossing point;przejście=passage crossing;most$=bridge;kładka=bridge;filar=pillar;słup$=pillar;" +
            "zakaz=out of bounds;zabronion=out of bounds;niedostępn=out of bounds;zamknięt=closed area;prywatn=private;posesja=private;wysokiego napięcia=major power line;linia energetyczna=power line;linia energatyczna=power line;linia elektryczna=power line;kolejka linowa=cableway;słupy=pylons;tramwaj=tramway;linia kolejowa=railway;kolej=railway;tory$=railway;rurociąg=pipeline;" +
            "wieża=tower;wieżyczka=small tower;ambona=small tower;wysok=high;monument=cairn;pomnik=cairn;studnia=well;źródło=spring;strumień=stream;potok=stream;ciek=watercourse;wodn=water;woda=water;jezioro=lake;staw$=pond;bagno=marsh;bagna=marsh;mokradło=marsh;roślinność=vegetation;podszyt=undergrowth;żywopłot=hedge;wiatrołom=windfall;wykrot=root stock;powalone drzewo=fallen tree;las$=forest;las,=forest;lasu$=forest;drzewo=tree;krzak=bush;krzew=bush;grunty uprawne=cultivated land;uprawn=cultivated;pole$=field;podłoże=ground;teren=area;otwart=open;łąka=open land;sad$=orchard;winnica=vineyard;jednym kierunku=one direction;powolny bieg=slow running;bieg=running;" +
            "utwardzon=paved;asfalt=paved;żwir=gravel;droga=road;autostrada=motorway;ścieżka=path;chodnik=footpath;duż=large;mał=small;bardzo=very;minimaln=minimum;rozmiar=size;szerokość=width;obszar=area;obiekt=feature;wyróżniając=prominent;wyraźn=distinct;niewyraźn=indistinct;granica=boundary;krawędź=edge;obrys=outline;linia=line;liniow=line;punkt=point;trasa=course;nie$=not;i$=and;lub$=or;z$=with;ze$=with;dla$=for;legenda=legend;wielopoziom=multi-level;czarn=black;biał=white;zielon=green;brązow=brown;niebiesk=blue;żółt=yellow",

            // Croatian, Bosnian, Serbian in Latin letters, Slovenian
            "hr|" +
            "grupa kamenih=boulder cluster;skupina kamenih=boulder cluster;logo=logo;neprelaz=impassable;neprohod=impassable;nepremost=impassable;neprehod=impassable;nepropust=impassable;prelaz=passable;prehod=passable;prohod=passable;kameni zid=stone wall;kamnit zid=stone wall;suhozid=stone wall;potporni zid=retaining wall;podporni zid=retaining wall;zid$=wall;zidovi=wall;ograda=fence;ograja=fence;rukohvat=railing;vrata=gate;srušen=ruined;porušen=ruined;ruševin=ruin;ruina=ruin;" +
            "ogromn=gigantic;divovsk=gigantic;skupina stijena=boulder cluster;grupa stijena=boulder cluster;skupina kamen=boulder cluster;skupina balvan=boulder cluster;polje stijena=boulder field;kamenit=stony;kamnit=stony;kamenolom=quarry;kameno obilježje=cairn;stijena=boulder;kamen$=boulder;balvan=boulder;litica=cliff;stena$=cliff;špilja=cave;jama$=pit;brežuljak=knoll;humak=knoll;vzpetina=knoll;izdužen=elongated;udubljenje=depression;udubina=depression;vdolbina=depression;rupa=pit;slojnica=contour;izohipsa=contour;plastnica=contour;" +
            "zgrada=building;kuća=building;stavba=building;hiša=building;nadstrešnica=canopy;nadstrešek=canopy;stepenice=stairway;stubište=stairway;stopnice=stairway;podhod=underpass;pothodnik=underpass;tunel=tunnel;prolaz=passage crossing;prijelaz=crossing;most$=bridge;stup$=pillar;zabranjen=out of bounds;prepovedan=out of bounds;zatvoren=closed area;privatn=private;zaseb=private;dalekovod=major power line;daljnovod=major power line;žičara=cableway;tramvaj=tramway;pruga=railway;željeznic=railway;železnic=railway;cjevovod=pipeline;cevovod=pipeline;" +
            "toranj=tower;stolp=tower;visok=high;zdenac=well;bunar=well;vodnjak=well;izvor=spring;potok=stream;jarak=ditch;vod=water;jezero=lake;ribnjak=pond;močvar=marsh;raslinje=vegetation;vegetacija=vegetation;živica=hedge;vjetroizval=windfall;šuma=forest;gozd=forest;drvo=tree;drevo=tree;grm$=bush;obrađen=cultivated;obdelan=cultivated;polje=field;otvoren=open;odprt=open;voćnjak=orchard;vinograd=vineyard;jednom smjeru=one direction;popločen=paved;asfalt=paved;šljunak=gravel;makadam=gravel;otisak=footprint;" +
            "cesta=road;put$=path;staza=path;steza=path;velik=large;mal=small;vrlo=very;najmanj=minimum;minimaln=minimum;veličina=size;širina=width;površina=area;područje=area;detalj=feature;istaknut=prominent;poseb=special;granica=boundary;rub$=edge;meja=boundary;obris=outline;linija=line;črta=line;linijski=line;ne$=not;i$=and;in$=and;ili$=or;ali$=or;s$=with;za$=for;legenda=legend;više razina=multi-level;crn=black;bijel=white;zelen=green;smeđ=brown;plav=blue;žut=yellow",

            "hu+|" +
            "szezonális=seasonally;nagyméretű tartóoszlop=large carrying masts;áthatolhatatlan sziklafal=impassable cliff;áthatolhatatlan szikla=impassable cliff;domborzati=landform;nem szabad belépni=out of bounds;^széle$=edge;^logó=logo;embléma=logo;nagy szikla=large boulder;nag y szikla=large boulder;megnövelt=enlarged;burkolatlan=unpaved;áthatolhatatlan=impassable;átgázolhatatlan=impassable;átjárhatatlan=impassable;leküzdhetetlen=impassable;járhatatlan=impassable;áthatolható=passable;átgázolható=passable;átjárható=passable;leküzdhető=passable;kőfal=stone wall;kőkerítés=stone wall;támfal=retaining wall;^fal$=wall;^fal,=wall;kerítés=fence;korlát=railing;^kapu=gate;romos=ruined;^rom$=ruin;^romok=ruin;" +
            "óriás=gigantic;sziklacsoport=boulder cluster;kőcsoport=boulder cluster;sziklamező=boulder field;kőmező=stony ground;köves=stony;kőbánya=quarry;sziklatömb=boulder;sziklafal=cliff;sziklás=rocky;szikla=boulder;^szirt=cliff;^kő$=boulder;barlang=cave;domb=knoll;^kúp=knoll;hosszúkás=elongated;mélyedés=depression;^töbör=depression;gödör=pit;lyuk=pit;" +
            "szintvonal=contour;főszintvonal=index contour;alapszintvonal=contour;segédszintvonal=form line;eséstüske=slope line;földfal=earth wall;földletörés=earth bank;^letörés=earth bank;vízmosás=gully;árok=ditch;épület=building;^ház=building;fedett=canopy;mennyezet=canopy;előtető=canopy;lépcső=stairway;aluljáró=underpass;alagút=tunnel;átkelőhely=crossing point;átjáró=passage crossing;^híd=bridge;pillér=pillar;tartóoszlop=pillar;" +
            "tiltott=out of bounds;tilos=out of bounds;nem lehet belépni=out of bounds;^zárt=closed area;lezárt=closed area;magán=private;nagyfeszültség=major power line;nagy villamos=major power line;távvezeték=power line;légvezeték=power line;villanyvezeték=power line;kötélpálya=cableway;^sílift=skilift;villamosvonal=tramway;^villamos$=tramway;vasút=railway;csővezeték=pipeline;" +
            "torony=tower;magasles=small tower;magas$=high;határjel=cairn;határkő=cairn;emlékmű=cairn;kőhalom=cairn;^kút=well;forrás=spring;patak=stream;vízfolyás=watercourse;vízrajz=water;víztest=body of water;^víz=water;^tó$=lake;tavacska=pond;mocsár=marsh;növényzet=vegetation;aljnövény=undergrowth;sövény=hedge;széldöntés=windfall;kidőlt fa=fallen tree;gyökértányér=root stock;^erdő=forest;^fa$=tree;bokor=bush;művelt=cultivated;szántó=cultivated land;nyílt=open;gyümölcsös=orchard;szőlő=vineyard;egy irány=one direction;futhatósági irány=one direction;futható=runnable;lassan=slow;" +
            "burkolt=paved;aszfalt=paved;kavics=gravel;murva=gravel;alapterület=footprint;lábnyom=footprint;^út$=road;^út,=road;földút=vehicle track;talajút=road;gyalogút=footpath;ösvény=path;autópálya=motorway;^nagy=large;^kis$=small;^kicsi=small;^nagyon=very;minimális=minimum;méret=size;szélesség=width;terület=area;tereptárgy=feature;jellegzetes=prominent;kiemelkedő=prominent;különleges=special;^határ=boundary;szegély=edge;körvonal=outline;vonal=line;" +
            "ellenőrzőpont=control;^pálya=course;^nem$=not;^és$=and;^vagy=or;jelmagyarázat=legend;többszintes=multi-level;fekete=black;fehér=white;zöld=green;barna=brown;^kék=blue;sárga=yellow",

            // Russian, Ukrainian and Bulgarian
            "ru|" +
            "сезон=seasonally;великі опорні стовпи=large carrying masts;разрушена земя=broken ground;по за районом=out of bounds;поза районом=out of bounds;логотип=logo;без покрытия=unpaved;непреодолим=impassable;непроходим=impassable;непрохідн=impassable;нездоланн=impassable;не перетинається=impassable;не долається=impassable;преодолим=passable;проходим=passable;прохідн=passable;каменная стена=stone wall;кам'яна стіна=stone wall;кам’яний мур=stone wall;подпорная стена=retaining wall;подпорн=retaining;підпірн=retaining;стена=wall;стіна=wall;мур$=wall;ограда=fence;огорожа=fence;паркан=fence;забор=fence;изгородь=fence;перила=railing;поручн=railing;ворота=gate;калитка=gate;разрушен=ruined;зруйнован=ruined;развалин=ruin;руїн=ruin;руин=ruin;" +
            "огромн=gigantic;гигантск=gigantic;гігантськ=gigantic;група каменів=boulder cluster;група валунів=boulder cluster;группа валунов=boulder cluster;груда валунов=boulder cluster;группа камней=boulder cluster;каменистое поле=boulder field;кам’яний розсип=boulder field;кам’яний осип=boulder field;каменная россыпь=boulder field;каменист=stony;кам'янист=stony;кам’янист=stony;карьер=quarry;кар'єр=quarry;кам’яний копець=cairn;копець=cairn;тур$=cairn;валун=boulder;камень=boulder;камінь=boulder;камни=boulder;обрыв=cliff;скал=cliff;скель=cliff;пещера=cave;печера=cave;бугор=knoll;микробугорок=knoll;мікрогорбик=knoll;пагорб=knoll;холм=knoll;хълм=knoll;вытянут=elongated;подовжен=elongated;удължен=elongated;западина=depression;мікрояма=depression;падина=depression;впадина=depression;яма=pit;воронка=pit;" +
            "горизонталь=contour;бергштрих=slope line;берґштрих=slope line;линия на наклон=slope line;земляной вал=earth wall;земляний вал=earth wall;земляной обрыв=earth bank;промоина=gully;канава=ditch;здание=building;строение=building;будівля=building;сграда=building;дом$=building;навес=canopy;навіс=canopy;лестница=stairway;сходи$=stairway;стълби=stairway;ступени=stairway;подземный переход=underpass;туннель=tunnel;тоннель=tunnel;тунель=tunnel;тунел=tunnel;проход=passage crossing;прохід=passage crossing;переход=crossing;перетину=crossing;мост=bridge;міст$=bridge;столб=pillar;" +
            "запретн=out of bounds;запрещ=out of bounds;запрет=out of bounds;заборонен=out of bounds;забранен=out of bounds;обмеженим доступом=out of bounds;закрыт=closed area;закрит=closed area;затворен=closed area;частн=private;приватн=private;высоковольтн=major power line;високовольтн=major power line;лэп$=power line;линия электропередач=power line;лінія електропередач=power line;лінії електропередач=power line;електропровод=power line;канатная дорога=cableway;опорні стовпи=pylons;опоры=pylons;трамва=tramway;железная дорога=railway;залізниця=railway;железопътн=railway;трубопров=pipeline;" +
            "башня=tower;вежа=tower;вышка=tower;вишка=tower;кула$=tower;высок=high;висок=high;колодец=well;колодязь=well;криниця=well;кладенец=well;источник=spring;родник=spring;джерело=spring;извор=spring;ручей=stream;струмок=stream;поток=stream;водоток=watercourse;водоём=body of water;водоем=body of water;водойма=body of water;водн=water;вода=water;гидрографи=water;гідрографі=water;озеро=lake;пруд=pond;ставок=pond;болот=marsh;блат=marsh;растительность=vegetation;рослинність=vegetation;растителност=vegetation;подлесок=undergrowth;живая изгородь=hedge;живопліт=hedge;жив плет=hedge;поваленное дерево=fallen tree;бурелом=windfall;ветровал=windfall;вывороченн=root stock;выворотень=root stock;вивороте=root stock;лес$=forest;лес,=forest;ліс$=forest;ліс,=forest;гора$=forest;дерево=tree;куст=bush;кущ=bush;пашня=cultivated land;угіддя=cultivated land;возделыв=cultivated;культивован=cultivated;грунт=ground;ґрунт=ground;открыт=open;відкрит=open;сад$=orchard;виноградник=vineyard;определенном направлении=one direction;определённом направлении=one direction;одном направлении=one direction;певному напрямку=one direction;одному напрямку=one direction;бег$=running;біг$=running;" +
            "покрытием=paved;асфальт=paved;мощен=paved;гравий=gravel;гравійн=gravel;дорога=road;дорога,=road;тропа=path;тропинка=path;стежка=path;пътека=path;път$=road;больш=large;велик=large;голям=large;маленьк=small;мал=small;очень=very;дуже=very;минимальн=minimum;мінімальн=minimum;размер=size;розмір=size;ширин=width;территория=area;територія=area;площад=area;ділянка=area;район=area;объект=feature;об’єкт=feature;об'єкт=feature;особый=special;особлив=special;внемасштабн=small;граница=boundary;границя=boundary;межа=boundary;кордон=boundary;контур=outline;край$=edge;линия=line;лінія=line;линейн=line;лінійн=line;" +
            "дистанция=course;не$=not;и$=and;і$=and;та$=and;или$=or;або$=or;с$=with;з$=with;для$=for;легенда=legend;условные=legend;многоуровнев=multi-level;багаторівнев=multi-level;черн=black;чорн=black;бел=white;біл=white;зелен=green;коричнев=brown;син=blue;желт=yellow;жовт=yellow",

            "tr|" +
            "mevsim=seasonally;büyük taşıyıcı direk=large carrying masts;geçiş bölümü=crossing;taraf=side;logo=logo;geçilemez=impassable;geçilmez=impassable;aşılamaz=impassable;geçilebilir=passable;aşılabilir=passable;taş duvar=stone wall;istinat duvar=retaining wall;istinat=retaining;duvar=wall;canlı çit=hedge;çit$=fence;çitler=fence;tel örgü=fence;korkuluk=railing;kapı$=gate;yıkık=ruined;harabe=ruin;devasa=gigantic;dev$=gigantic;kaya küme=boulder cluster;kaya grub=boulder cluster;kayalık=boulder field;taşlı=stony;taş ocağı=quarry;taş yığını=cairn;sınır taşı=cairn;anıt=cairn;kaya yüzü=cliff;kaya=boulder;uçurum=cliff;yar$=cliff;mağara=cave;tepecik=knoll;tepe$=knoll;uzun=elongated;çöküntü=depression;çukur=pit;" +
            "eşyükselti=contour;eğim çizgisi=slope line;toprak set=earth wall;hendek=ditch;bina=building;ev$=building;gölgelik=canopy;sundurma=canopy;üstü kapalı=canopy;merdiven=stairway;alt geçit=underpass;tünel=tunnel;geçiş noktası=crossing point;geçit=passage crossing;köprü=bridge;sütun=pillar;girilmeyecek=out of bounds;girilmez=out of bounds;yasak=out of bounds;kapalı alan=closed area;kapalı=closed area;özel mülk=private;yüksek gerilim=major power line;elektrik hattı=power line;enerji hattı=power line;teleferik=cableway;taşıyıcı direk=pylons;tramvay=tramway;demiryolu=railway;boru hattı=pipeline;" +
            "kule$=tower;yüksek=high;kuyu=well;kaynak=spring;dere$=stream;akarsu=watercourse;su$=water;göl$=lake;gölet=pond;bataklık=marsh;bitki örtüsü=vegetation;devrik ağaç=fallen tree;kök=root stock;orman=forest;ağaç=tree;çalı=bush;ekili=cultivated;arazi=land;zemin=ground;açık=open;meyve bahçesi=orchard;üzüm bağı=vineyard;tek yönde=one direction;yavaş=slow;koşu=running;koşul=runnable;kaplamalı=paved;kaldırım=paved;asfalt=paved;çakıl=gravel;kapladığı alan=footprint;" +
            "yol$=road;patika=path;büyük=large;küçük=small;çok$=very;minimum=minimum;genişlik=width;boyut=size;alan=area;bölge=area;nesne=feature;belirgin=prominent;özel$=special;sınır=boundary;kenar=edge;çizgi=line;çizgisel=line;değil=not;ve$=and;veya$=or;ile$=with;lejant=legend;çok katlı=multi-level;siyah=black;beyaz=white;yeşil=green;kahverengi=brown;mavi=blue;sarı=yellow",

            // Chinese (simplified and traditional)
            "zh+|" +
            "季节=seasonally;季節=seasonally;大石群=boulder cluster;高围栏=high fence;高圍欄=high fence;长土丘=elongated knoll;長土丘=elongated knoll;長形=elongated;长形=elongated;铺装道路=paved road footprint;鋪裝道路=paved road footprint;出界=out of bounds;界外=out of bounds;图标=logo;圖標=logo;不可翻越=impassable;不可通行=impassable;不可通过=impassable;不可通過=impassable;不可穿越=impassable;不能通过=impassable;不能通過=impassable;不可逾越=impassable;可翻越=passable;可通行=passable;可通过=passable;可通過=passable;可穿越=passable;石墙=stone wall;石牆=stone wall;挡土墙=retaining wall;擋土牆=retaining wall;围墙=wall;圍牆=wall;高墙=high wall;墙=wall;牆=wall;围栏=fence;圍欄=fence;栅栏=fence;柵欄=fence;栏杆=railing;欄杆=railing;残破=ruined;殘破=ruined;破损=ruined;废墟=ruin;廢墟=ruin;" +
            "超大巨石=large boulder;大巨石=gigantic boulder;巨石=gigantic boulder;石群=boulder cluster;石块地=boulder field;石塊地=boulder field;碎石地=stony ground;采石场=quarry;石标=cairn;石標=cairn;大石=large boulder;石块=boulder;石塊=boulder;石头=boulder;陡崖=cliff;悬崖=cliff;懸崖=cliff;石崖=rock face cliff;岩石=rock;山洞=cave;岩洞=cave;土丘=knoll;小丘=knoll;狭长=elongated;狹長=elongated;凹地=depression;洼地=depression;窪地=depression;土坑=pit;坑=pit;" +
            "等高线=contour;等高線=contour;示坡线=slope line;示坡線=slope line;土崖=earth bank;土墙=earth wall;冲沟=gully;建筑物=building;建築物=building;房屋=building;架空顶建筑=canopy;可通过建筑物=canopy;可通過建築物=canopy;不可通过建筑物=building;不可通過建築物=building;顶棚=canopy;雨棚=canopy;台阶=stairway;台階=stairway;楼梯=stairway;樓梯=stairway;地下通道=underpass;隧道=tunnel;通过点=crossing point;通過點=crossing point;可通过口=crossing point;桥=bridge;橋=bridge;支柱=pillar;" +
            "禁区=out of bounds;禁區=out of bounds;禁止=out of bounds;封闭=closed area;封閉=closed area;私人=private;主输电线=major power line;高压=major power line;高壓=major power line;输电线=power line;輸電線=power line;电线=power line;電線=power line;索道=cableway;铁塔=pylons;轻轨=tramway;輕軌=tramway;电车=tramway;铁路=railway;鐵路=railway;管道=pipeline;" +
            "塔=tower;高塔=high tower;小塔=small tower;水井=well;井=well;泉=spring;溪=stream;水道=watercourse;沟=ditch;溝=ditch;水体=body of water;水體=body of water;水域=water;水=water;湖=lake;池塘=pond;沼泽=marsh;沼澤=marsh;植被=vegetation;树篱=hedge;樹籬=hedge;倒树=fallen tree;倒木=fallen tree;树根=root stock;树林=forest;樹林=forest;森林=forest;树=tree;樹=tree;灌木=bush;耕地=cultivated land;空旷地=open land;开阔地=open land;果园=orchard;果園=orchard;葡萄园=vineyard;一个方向=one direction;一個方向=one direction;单向=one direction;慢跑=slow running;" +
            "铺装=paved;鋪裝=paved;碎石=gravel;公路=road;道路=road;小路=path;小径=path;人行径=footpath;人行徑=footpath;特别大=very large;小=small;大=large;最小=minimum;宽度=width;区域=area;區域=area;特征物=feature;特徵物=feature;特殊=special;突出=prominent;边界=boundary;邊界=boundary;边缘=edge;線=line;线=line;或=or;和=and;图例=legend;圖例=legend;多层=multi-level;多層=multi-level;黑=black;白=white;绿=green;綠=green;棕=brown;蓝=blue;藍=blue;黄=yellow"
        };

        static Language[] languages;

        static Language[] Languages()
        {
            if (languages != null) return languages;
            var list = new List<Language>();
            foreach (string table in Tables)
            {
                int bar = table.IndexOf('|');
                string id = table.Substring(0, bar);
                var lang = new Language { id = id.TrimEnd('+'), compounds = id.EndsWith("+") };
                foreach (string pair in table.Substring(bar + 1).Split(';'))
                {
                    int eq = pair.IndexOf('=');
                    if (eq < 0) continue;
                    string word = pair.Substring(0, eq);
                    var w = new Word { own = word.TrimStart('^').TrimEnd('$'), english = pair.Substring(eq + 1), start = word.StartsWith("^") || !lang.compounds, end = word.EndsWith("$") };
                    w.text = Fold(word.TrimStart('^').TrimEnd('$'));
                    if (w.text.Length == 0) continue;
                    if (!lang.words.TryGetValue(w.text[0], out List<Word> same)) lang.words[w.text[0]] = same = new List<Word>();
                    same.Add(w);
                }
                foreach (List<Word> same in lang.words.Values) same.Sort((a, b) => b.text.Length.CompareTo(a.text.Length));
                list.Add(lang);
            }
            return languages = list.ToArray();
        }

        // Small letters without their marks (ä = a, ø = o, ř = r), so a name whose marks were lost is still known
        static string Fold(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char ch in Composed(s.ToLowerInvariant(), NormalizationForm.FormD))
            {
                if (ch >= 0x300 && ch < 0x370) continue;
                switch (ch)
                {
                    case 'ß': sb.Append("ss"); break;
                    case 'æ': sb.Append("ae"); break;
                    case 'œ': sb.Append("oe"); break;
                    case 'ø': sb.Append('o'); break;
                    case 'ł': sb.Append('l'); break;
                    case 'đ': sb.Append('d'); break;
                    case 'ı': sb.Append('i'); break;
                    case 'ґ': sb.Append('г'); break;
                    case '’': case '‘': case '´': case '`': sb.Append('\''); break;
                    default: sb.Append(ch); break;
                }
            }
            return sb.ToString();
        }

        static string Composed(string s, NormalizationForm form)
        {
            foreach (char ch in s)
            {
                if (ch < 0x80) continue;
                try { return s.Normalize(form); }
                catch (Exception) { return s; }   // half a letter pair, or no tables on this computer
            }
            return s;
        }

        static bool IsLetter(char c) => char.IsLetter(c) || c == '\'';
        static bool IsLost(char c) => c == '\uFFFD' || c == '?';

        // Reads a folded name with one language's words: how many of its letters they explain, and the name in English
        static int Read(string name, Language lang, StringBuilder english)
        {
            int known = 0, i = 0;
            bool wordStart = true;
            while (i < name.Length)
            {
                char c = name[i];
                if (!IsLetter(c) && !IsLost(c))
                {
                    if (english != null && c == ',') english.Append(',');
                    wordStart = true;
                    i++;
                    continue;
                }
                Word hit = Find(name, i, lang, wordStart);
                if (hit != null)
                {
                    foreach (char ch in hit.text) if (ch != ' ') known++;
                    if (english != null && hit.english.Length > 0)
                    {
                        if (english.Length > 0) english.Append(' ');
                        english.Append(hit.english);
                    }
                    i += hit.text.Length;
                    wordStart = false;
                    // The word's ending ("passierbar|e"); where words are written together the next one may follow at once
                    if (!lang.compounds)
                        while (i < name.Length && IsLetter(name[i])) { i++; if (hit.text.Length >= 5) known++; }
                    continue;
                }
                wordStart = false;
                i++;
                if (!lang.compounds) while (i < name.Length && IsLetter(name[i])) i++;
            }
            return known;
        }

        static Word Find(string name, int at, Language lang, bool wordStart)
        {
            char first = name[at];
            if (IsLost(first))
            {
                // A lost first letter: any word that fits the rest
                if (at + 1 >= name.Length || !IsLetter(name[at + 1])) return null;
                Word best = null;
                foreach (List<Word> all in lang.words.Values)
                    foreach (Word w in all)
                        if (w.text.Length > 4 && (best == null || w.text.Length > best.text.Length) && Fits(name, at, w, wordStart)) best = w;
                return best;
            }
            if (!lang.words.TryGetValue(first, out List<Word> words)) return null;
            foreach (Word w in words) if (Fits(name, at, w, wordStart)) return w;
            return null;
        }

        static bool Fits(string name, int at, Word w, bool wordStart)
        {
            if (w.start && !wordStart) return false;
            string t = w.text;
            if (at + t.Length > name.Length) return false;
            int lost = 0;
            for (int k = 0; k < t.Length; k++)
            {
                char c = name[at + k];
                if (c == t[k]) continue;
                if (!IsLost(c) || !IsLetter(t[k]) || ++lost > 2) return false;
            }
            if (lost > 0 && t.Length < 4) return false;
            return !w.end || at + t.Length == name.Length || !IsLetter(name[at + t.Length]);
        }

        static int Letters(string name)
        {
            int n = 0;
            foreach (char c in name) if (IsLetter(c)) n++;
            return n;
        }

        // ---- Letters ----

        // The upper halves of the Windows alphabets old programs wrote names in
        const string West = "€\u0081‚ƒ„…†‡ˆ‰Š‹Œ\u008dŽ\u008f\u0090‘’“”•–—˜™š›œ\u009džŸ\u00a0¡¢£¤¥¦§¨©ª«¬\u00ad®¯°±²³´µ¶·¸¹º»¼½¾¿ÀÁÂÃÄÅÆÇÈÉÊËÌÍÎÏÐÑÒÓÔÕÖ×ØÙÚÛÜÝÞßàáâãäåæçèéêëìíîïðñòóôõö÷øùúûüýþÿ";
        const string East = "€\u0081‚\u0083„…†‡\u0088‰Š‹ŚŤŽŹ\u0090‘’“”•–—\u0098™š›śťžź\u00a0ˇ˘Ł¤Ą¦§¨©Ş«¬\u00ad®Ż°±˛ł´µ¶·¸ąş»Ľ˝ľżŔÁÂĂÄĹĆÇČÉĘËĚÍÎĎĐŃŇÓÔŐÖ×ŘŮÚŰÜÝŢßŕáâăäĺćçčéęëěíîďđńňóôőö÷řůúűüýţ˙";
        const string Cyrillic = "ЂЃ‚ѓ„…†‡€‰Љ‹ЊЌЋЏђ‘’“”•–—\u0098™љ›њќћџ\u00a0ЎўЈ¤Ґ¦§Ё©Є«¬\u00ad®Ї°±Ііґµ¶·ё№є»јЅѕїАБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдежзийклмнопрстуфхцчшщъыьэюя";
        const string Turkish = "€\u0081‚ƒ„…†‡ˆ‰Š‹Œ\u008d\u008e\u008f\u0090‘’“”•–—˜™š›œ\u009d\u009eŸ\u00a0¡¢£¤¥¦§¨©ª«¬\u00ad®¯°±²³´µ¶·¸¹º»¼½¾¿ÀÁÂÃÄÅÆÇÈÉÊËÌÍÎÏĞÑÒÓÔÕÖ×ØÙÚÛÜİŞßàáâãäåæçèéêëìíîïğñòóôõö÷øùúûüışÿ";
        const string Baltic = "€\u0081‚\u0083„…†‡\u0088‰\u008a‹\u008c¨ˇ¸\u0090‘’“”•–—\u0098™\u009a›\u009c¯˛\u009f\u00a0\u00a1¢£¤\u00a5¦§Ø©Ŗ«¬\u00ad®Æ°±²³´µ¶·ø¹ŗ»¼½¾æĄĮĀĆÄÅĘĒČÉŹĖĢĶĪĻŠŃŅÓŌÕÖ×ŲŁŚŪÜŻŽßąįāćäåęēčéźėģķīļšńņóōõö÷ųłśūüżž˙";
        // DOS letters, in the very oldest files (OCAD 6 on a computer set to code page 850)
        const string Dos = "ÇüéâäàåçêëèïîìÄÅÉæÆôöòûùÿÖÜø£Ø×ƒáíóúñÑªº¿®¬½¼¡«»░▒▓│┤ÁÂÀ©╣║╗╝¢¥┐└┴┬├─┼ãÃ╚╔╩╦╠═╬¤ðÐÊËÈıÍÎÏ┘┌█▄¦Ì▀ÓßÔÒõÕµþÞÚÛÙýÝ¯´\u00ad±‗¾¶§÷¸°¨·¹³²■\u00a0";
        static readonly string[] Alphabets = { West, East, Cyrillic, Turkish, Baltic, Dos };

        static bool HasHigh(string s)
        {
            foreach (char c in s) if (c >= 0x80) return true;
            return false;
        }

        // The bytes a name was made of when it was read with an alphabet; null when it holds letters outside of it
        static byte[] Bytes(string s, string alphabet)
        {
            var bytes = new byte[s.Length];
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] < 0x80) { bytes[i] = (byte)s[i]; continue; }
                int at = alphabet == null ? s[i] < 0x100 ? s[i] - 0x80 : -1 : alphabet.IndexOf(s[i]);
                if (at < 0) return null;
                bytes[i] = (byte)(0x80 + at);
            }
            return bytes;
        }

        static string Decode(byte[] bytes, string alphabet)
        {
            var chars = new char[bytes.Length];
            for (int i = 0; i < bytes.Length; i++) chars[i] = bytes[i] < 0x80 ? (char)bytes[i] : alphabet[bytes[i] - 0x80];
            return new string(chars);
        }

        // UTF-8 read as single letters ("StÃ¤ngsel"): only when every high byte is part of a right UTF-8 letter
        static string FromUtf8(string s)
        {
            if (!HasHigh(s)) return s;
            foreach (string alphabet in new[] { null, West, East, Cyrillic })
            {
                byte[] bytes = Bytes(s, alphabet);
                if (bytes == null) continue;
                try { return new UTF8Encoding(false, true).GetString(bytes); }
                catch (ArgumentException) { }
            }
            return s;
        }

        // How much of the names with special letters every language knows, at best. Marks count here: the letters a word was
        // written with must be the right ones, or "Skærm" and "Skжrm" would be as good
        static int Sense(List<string> names)
        {
            int best = 0;
            foreach (Language lang in Languages())
            {
                int sum = 0;
                foreach (string n in names) sum += Read(Fold(n), lang, null);
                best = Math.Max(best, sum);
            }
            // Letters no name is written with: signs, and marks in the middle of a word
            int odd = 0;
            foreach (string n in names)
                for (int i = 0; i < n.Length; i++)
                {
                    char c = n[i];
                    if (c < 0x80 || c == '–' || c == '°' || c == '´' || c == '’' || c == '²' || c == '±' || c == '\u00a0') continue;
                    if (!char.IsLetter(c)) { odd += 2; continue; }
                    // A capital right after a small letter, and letters of two alphabets in one word
                    if (i > 0 && char.IsUpper(c) && char.IsLower(n[i - 1])) odd += 2;
                    bool cyr = c >= 0x400 && c < 0x530;
                    if (i > 0 && n[i - 1] < 0x250 && char.IsLetter(n[i - 1]) && cyr) odd += 2;
                    if (i + 1 < n.Length && n[i + 1] < 0x250 && char.IsLetter(n[i + 1]) && cyr) odd += 2;
                }
            return best * 2 - odd;
        }

        // Puts the letters of all the names of a file right. eightBit: the names hold plain bytes of an unknown alphabet
        // (OCAD 6-10). Otherwise they were right when they were written, or spoilt by a program before that.
        static void MendLetters(List<string> names, bool eightBit, out Func<string, string> mend)
        {
            mend = s => s;
            var high = new List<string>();
            for (int i = 0; i < names.Count; i++) if (HasHigh(names[i])) high.Add(names[i]);
            if (high.Count == 0) return;
            var tries = new List<Func<string, string>>();
            Func<string, string> asRead = s => s;
            if (eightBit)
            {
                asRead = s => { byte[] b = Bytes(s, null); return b == null ? s : Decode(b, West); };
                foreach (string a in Alphabets) if (a != West) { string to = a; tries.Add(s => { byte[] b = Bytes(s, null); return b == null ? s : Decode(b, to); }); }
            }
            else
            {
                foreach (string from in new[] { null, West, East, Cyrillic, Turkish, Baltic, Dos })
                    foreach (string to in Alphabets)
                    {
                        if (from == to || from != null && from != West && to != West) continue;
                        string f = from, t = to;
                        tries.Add(s => { byte[] b = Bytes(s, f); return b == null ? s : Decode(b, t); });
                    }
            }
            mend = asRead;
            int sense = Sense(high.ConvertAll(s => asRead(s)));
            int need = Math.Max(4, sense / 25);
            foreach (Func<string, string> t in tries)
            {
                int now = Sense(high.ConvertAll(s => t(s)));
                if (now >= sense + need) { sense = now; mend = t; need = 1; }
            }
        }

        // ---- Language ----

        // The language most of the names are written in ("en", "sv", "no" ...), "" when none is known
        public static string LanguageOf(IEnumerable<string> names)
        {
            Language best = Main(names, out _);
            return best == null ? "" : best.id;
        }

        static Language Main(IEnumerable<string> names, out int letters)
        {
            Language[] all = Languages();
            var sum = new int[all.Length];
            letters = 0;
            foreach (string raw in names)
            {
                string n = Fold(raw ?? "");
                letters += Letters(n);
                for (int i = 0; i < all.Length; i++) sum[i] += Read(n, all[i], null);
            }
            int best = -1;
            for (int i = 0; i < all.Length; i++) if (sum[i] > 0 && (best < 0 || sum[i] > sum[best])) best = i;
            return best < 0 || sum[best] * 5 < letters ? null : all[best];
        }

        // The language of one name: the one that knows most of it. The language of the whole file wins when it is close.
        static Language Of(string folded, Language main)
        {
            Language[] all = Languages();
            Language best = null;
            double most = 0;
            foreach (Language lang in all)
            {
                double known = Read(folded, lang, null);
                if (known <= 0) continue;
                if (lang == main) known = known * 1.35 + 2;
                if (known > most) { most = known; best = lang; }
            }
            return best;
        }

        // Goes through a file's symbol names once, right after it has been read
        public static void Understand(MapFile map)
        {
            var symbols = new List<MapSymbol>();
            foreach (MapSymbol s in map.symbols.Values) if (!string.IsNullOrEmpty(s.name)) symbols.Add(s);
            if (symbols.Count == 0) return;
            foreach (MapSymbol s in symbols) s.name = FromUtf8(s.name);
            MendLetters(symbols.ConvertAll(s => s.name), map.eightBitNames, out Func<string, string> mend);
            foreach (MapSymbol s in symbols) s.name = Composed(mend(s.name), NormalizationForm.FormC);
            foreach (MapColor c in map.colors) if (!string.IsNullOrEmpty(c.name)) c.name = Composed(mend(FromUtf8(c.name)), NormalizationForm.FormC);

            Language main = Main(symbols.ConvertAll(s => s.name), out _);
            map.language = main == null ? "" : main.id;
            // Hungarian written on a western computer has õ and û for ő and ű
            if (map.language == "hu") foreach (MapSymbol s in symbols) s.name = s.name.Replace('õ', 'ő').Replace('û', 'ű').Replace('Õ', 'Ő').Replace('Û', 'Ű');
            foreach (MapSymbol s in symbols)
            {
                string english = Translate(s.name, main, out bool respelt);
                if (english == null) continue;
                if (!respelt) s.ownName = s.name;
                s.name = english;
            }
        }

        // A Swedish name whose marks were lost ("Stangsel", "St?ngsel") with them put back: the rules know the words with marks
        static string Respell(string name, string folded, Language lang)
        {
            if (folded.Length != name.Length || HasHigh(name) && name.IndexOf('\uFFFD') < 0) return null;
            char[] chars = name.ToCharArray();
            bool changed = false, wordStart = true;
            for (int i = 0; i < folded.Length; i++)
            {
                Word hit = IsLetter(folded[i]) || IsLost(folded[i]) ? Find(folded, i, lang, wordStart) : null;
                wordStart = !IsLetter(folded[i]);
                if (hit == null || hit.own.Length != hit.text.Length) continue;
                bool lost = false;
                for (int k = 0; k < hit.own.Length; k++) lost |= IsLost(folded[i + k]);
                if (!lost && hit.own.Length < 5) continue;   // "smal" is not "små"
                for (int k = 0; k < hit.own.Length; k++)
                    if (hit.own[k] >= 0x80) { chars[i + k] = hit.own[k]; changed = true; }
                i += hit.own.Length - 1;
                wordStart = false;
            }
            return changed ? new string(chars) : null;
        }

        // A name in English, or null when it is English or Swedish already or in no language that is known
        static string Translate(string name, Language main, out bool respelt)
        {
            respelt = false;
            string folded = Fold(name);
            Language lang = Of(folded, main);
            // Another language than the rest of the file: only when it knows most of a name that is long enough to tell
            if (lang != null && lang != main && main != null)
            {
                int known = Read(folded, lang, null);
                int letters = Letters(folded);
                bool otherLetters = false;   // Cyrillic, Chinese: no doubt what it is not
                foreach (char c in folded) otherLetters |= c >= 0x400;
                if (!otherLetters && (known < 6 || known < 8 && known < letters || known * 2 < letters)) lang = main;
                // An English or Swedish map: the rules read its names as they are, so only a name that is clearly another language's
                else if (!otherLetters && (main.id == "en" || main.id == "sv") && (known * 10 < letters * 7 || known < Read(folded, main, null) + 5)) lang = main;
            }
            if (lang == null) lang = main;
            if (lang == null || lang.id == "en") return null;
            if (lang.id == "sv")
            {
                respelt = true;
                return Respell(name, folded, lang);
            }
            var english = new StringBuilder();
            Read(folded, lang, english);
            string result = english.ToString();
            // Never lose a "no" the rules could read in the name as it stood
            if (SymbolRules.SaysClosed(name) && !SymbolRules.SaysClosed(result)) result = "impassable " + result;
            return result.Trim();
        }
    }
}
