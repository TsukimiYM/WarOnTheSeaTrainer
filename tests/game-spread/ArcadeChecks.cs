// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception
using System;
using System.IO;
using Alias = WotsExtendedTrainer;
namespace BepInEx { public static class Paths { public static string ConfigPath { get { throw new NotSupportedException("Test never reads an installed game directory."); } } } }
namespace WotsExtendedTrainer { internal static class TrainerPlugin { internal static void ReportWarning(string text) { } } }
internal static class ArcadeChecks
{
    private static int checks;
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); checks++; }
    private static void Near(double a,double b) { Check(Math.Abs(a-b)<.000001,a+" vs "+b); }
    // RC3 pure game-display aspect ratio: synthetic group sizes only. No real trajectory or engine code.
    private static void CheckGroupRanges()
    {
        double[] split={.5,.5,.5,.67,.60,.5,.5,.5,.5,.5};
        double[] atZero={.2,.2,.2,.2,.25,.2,.2,.2,.2,.2};
        double[] atSplit={.6,.5,.5,.45,.4,.5,.5,.5,.5,.5};
        double[] atMax={.8,.6,.6,.9,.75,.6,.6,.6,.6,.6};
        foreach(int f in new int[] {0,1,2,3,4,5,6,7,8,9}) {
            double x,y,xx,yy;
            double displayDistance=15;
            double width=Alias.ArcadeSpread.Width(f,displayDistance);
            double oldDepth=Alias.ArcadeSpread.Depth(f,displayDistance);
            Alias.ArcadeSpread.Sample(f,displayDistance,.4,.8,100,2,out x,out y);
            foreach(double invalid in new double[] {double.NaN,double.PositiveInfinity,double.NegativeInfinity,0,-1,-50}) {
                Near(Alias.ArcadeSpread.DepthAtGroupRange(f,displayDistance,invalid),oldDepth);
                Alias.ArcadeSpread.SampleAtGroupRange(f,displayDistance,invalid,.4,.8,100,2,out xx,out yy);
                Near(xx,x); Near(yy,y);
            }
            foreach(double invalidDistance in new double[] {0,-1,double.NaN,double.PositiveInfinity,double.NegativeInfinity}) {
                Near(Alias.ArcadeSpread.DepthAtGroupRange(f,invalidDistance,20),0);
                Alias.ArcadeSpread.SampleAtGroupRange(f,invalidDistance,20,.4,.8,100,2,out xx,out yy);
                Near(xx,0); Near(yy,0);
            }
            foreach(double group in new double[]{10,20,40}) {
                double t=displayDistance/group;
                double expected=t<=split[f] ? atZero[f]+(atSplit[f]-atZero[f])*t/split[f] :
                    atSplit[f]+(atMax[f]-atSplit[f])*(Math.Min(t,1)-split[f])/(1-split[f]);
                double depth=Alias.ArcadeSpread.DepthAtGroupRange(f,displayDistance,group);
                Near(depth/width,expected);
                Alias.ArcadeSpread.SampleAtGroupRange(f,displayDistance,group,.4,.8,100,2,out xx,out yy);
                Near(x,xx); Near(yy/depth,y/oldDepth);
                // Identical group ratio and RNG yield identical dimensionless coordinates despite unequal absolute widths.
                foreach(double fraction in new double[]{split[f]*.5,split[f],(1+split[f])*.5,1,1.25}) {
                    double distance=group*fraction, doubled=2*distance;
                    double w1=Alias.ArcadeSpread.Width(f,distance),w2=Alias.ArcadeSpread.Width(f,doubled);
                    double d1=Alias.ArcadeSpread.DepthAtGroupRange(f,distance,group),d2=Alias.ArcadeSpread.DepthAtGroupRange(f,doubled,2*group);
                    double expectedRatio=fraction<=split[f] ? atZero[f]+(atSplit[f]-atZero[f])*fraction/split[f] :
                        atSplit[f]+(atMax[f]-atSplit[f])*(Math.Min(fraction,1)-split[f])/(1-split[f]);
                    Near(d1/w1,expectedRatio); Near(d2/w2,expectedRatio);
                    Near(d1/w1,d2/w2);
                    Alias.ArcadeSpread.SampleAtGroupRange(f,distance,group,-.3,.7,125,1.75,out xx,out yy);
                    Alias.ArcadeSpread.SampleAtGroupRange(f,doubled,2*group,-.3,.7,125,1.75,out x,out y);
                    Near(xx/w1,x/w2); Near(yy/d1,y/d2);
                    Check(Math.Abs(xx-x)>.0001,"absolute displayed size is not fixed");
                }
                Alias.ArcadeSpread.Sample(f,displayDistance,.4,.8,100,2,out x,out y);
            }
        }
        Near(Alias.ArcadeSpread.DepthAtGroupRange(6,5,double.Epsilon)/Alias.ArcadeSpread.Width(6,5),.6);
    }


    private static void CheckOptionalConfigLocation()
    {
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sigma-location-"+Guid.NewGuid().ToString("N"));
        string legacyDir=Path.Combine(root,"WotsTrainer");
        string legacy=Path.Combine(legacyDir,"ship-sigma.ini");
        string current=Path.Combine(root,"ship-sigma.ini");
        int warnings=0, infos=0;
        Action<string> warning=s=>{
            if(s.Contains("optional legacy"))infos++;
            else warnings++;
        };
        try {
            // No config directory exists. Empty and missing optional locations must not warn.
            Alias.ShipSigmaOverrides.LoadText("x=2.25",warning);
            Alias.ShipSigmaOverrides.LoadFromConfigDirectory(root,warning);
            Near(Alias.ShipSigmaOverrides.Get("x",1),1);
            Check(!Directory.Exists(root)&&warnings==0&&infos==0,"missing parent stays absent, no warnings");
            Alias.ShipSigmaOverrides.LoadFromConfigDirectory(null,warning);
            Alias.ShipSigmaOverrides.LoadFromConfigDirectory("",warning);
            Check(warnings==2&&infos==0,"missing config root warns only, no exception");
            warnings=0;
            Directory.CreateDirectory(root);
            Alias.ShipSigmaOverrides.LoadFromConfigDirectory(root,warning);
            Check(!File.Exists(current)&&warnings==0&&infos==0,"missing optional file normal");

            // Legacy only: info, no read or mutation, even if legacy content is malformed.
            Directory.CreateDirectory(legacyDir);
            const string oldText="x=2.2\ninvalid";
            File.WriteAllText(legacy,oldText);
            Alias.ShipSigmaOverrides.LoadFromConfigDirectory(root,warning);
            Near(Alias.ShipSigmaOverrides.Get("x",1),1);
            Check(warnings==0&&infos==1&&!File.Exists(current)&&File.ReadAllText(legacy)==oldText,"migration info only, no legacy read/copy");

            // New user file has priority; old location remains untouched and silent.
            const string newText="x=3.3";
            File.WriteAllText(current,newText);
            Alias.ShipSigmaOverrides.LoadFromConfigDirectory(root,warning);
            Near(Alias.ShipSigmaOverrides.Get("x",1),3.3);
            Check(warnings==0&&infos==1&&File.ReadAllText(current)==newText&&File.ReadAllText(legacy)==oldText,"new optional config loaded; no migration with both files");
            File.Delete(legacy);
            Directory.Delete(legacyDir,false);
            Alias.ShipSigmaOverrides.LoadFromConfigDirectory(root,warning);
            Near(Alias.ShipSigmaOverrides.Get("x",1),3.3);
            Check(warnings==0&&infos==1,"new-only config loaded");

            // Errors in a real present file remain visible. Removal clears stale overrides.
            File.WriteAllText(current,"x=NaN");
            Alias.ShipSigmaOverrides.LoadFromConfigDirectory(root,warning);
            Near(Alias.ShipSigmaOverrides.Get("x",1),1);
            Check(warnings==1&&infos==1,"malformed current config warns");
            File.Delete(current);
            Alias.ShipSigmaOverrides.LoadText("x=3.3",warning);
            Alias.ShipSigmaOverrides.LoadFromConfigDirectory(root,warning);
            Near(Alias.ShipSigmaOverrides.Get("x",1),1);
            Check(warnings==1&&infos==1,"removed config clears stale data silently");

            // Direct load still catches platform missing-file and missing-parent exceptions.
            Alias.ShipSigmaOverrides.LoadFile(current,warning);
            Alias.ShipSigmaOverrides.LoadFile(Path.Combine(root,"absent","ship-sigma.ini"),warning);
            Check(warnings==1&&infos==1,"direct missing file or parent does not warn");
        } finally {
            // Only paths created by this isolated fixture; no recursive delete or live config.
            if(File.Exists(current))File.Delete(current);
            if(File.Exists(legacy))File.Delete(legacy);
            if(Directory.Exists(legacyDir))Directory.Delete(legacyDir,false);
            if(Directory.Exists(root))Directory.Delete(root,false);
            Alias.ShipSigmaOverrides.Clear();
        }
    }

    private static int Main()
    {
        Near(Alias.ArcadeSpread.Width(2,15),.89*210);
        Near(Alias.ArcadeSpread.Width(4,15),211.5);
        Near(Alias.ArcadeSpread.Width(3,15), Alias.ArcadeSpread.Width(9,15));
        Check(Alias.ArcadeSpread.Depth(3,15)>Alias.ArcadeSpread.Depth(9,15),"French/Italian shape");
        Check(Alias.ArcadeSpread.Family("germany","Battlecruiser","AGIR")==6,"exact exception");
        Check(Alias.ArcadeSpread.Family("japan","Destroyer","sc_yamagiri")==7,"no substring");
        Check(Alias.ArcadeSpread.Family("japan","Heavy_Cruiser","other")==8,"Japanese CA");
        Check(Alias.ArcadeSpread.Family(null,"Battleship",null)==1,"unknown nation BB");
        foreach(int f in new int[] {0,1,2,3,4,5,6,7,8,9}) {
            double x,y,xx,yy,old,now,h=Alias.ArcadeSpread.Width(f,15)*.5,d=Alias.ArcadeSpread.Depth(f,15)*.5;
            var rng=new Random(19027);
            for(int n=0;n<1000;n++) {
                double u=rng.NextDouble()*2-1,v=rng.NextDouble()*2-1;
                Alias.ArcadeSpread.Sample(f,15,u,v,100,1,out x,out y);
                Alias.ArcadeSpread.Sample(f,15,u,v,150,1,out xx,out yy); Near(x*1.5,xx); Near(y*1.5,yy);
                old=x*x/(h*h)+y*y/(d*d); Check(old<=1.00000001,"bounded");
                Alias.ArcadeSpread.Sample(f,15,u,v,100,3,out xx,out yy);
                now=xx*xx/(h*h)+yy*yy/(d*d); Check(now<=old+.00000001,"independent sigma");
            }
        }
        CheckGroupRanges();
        CheckOptionalConfigLocation();
        int bad=0;
        Alias.ShipSigmaOverrides.LoadText("Iowa44=1.7\niowa44=2.05\niowa44=invalid\nde grasse=2\n../bad=2",s=>bad++);
        Near(Alias.ShipSigmaOverrides.Get("IOWA44",1),2.05);Near(Alias.ShipSigmaOverrides.Get("de grasse",1),2);
        Check(bad>=2,"invalid lines");Alias.ShipSigmaOverrides.Clear();
        Near(Alias.ShipSigmaOverrides.Get("IOWA44",1),1);
        Console.WriteLine("PASS: "+checks+" game random-sample/config invariants"); return 0;
    }
}
