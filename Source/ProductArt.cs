// SPDX-License-Identifier: AGPL-3.0-only
// Local presentation only. Finish selection does not interact with Bluetooth.
using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace NothingAudio {
    sealed class ProductArt {
        readonly Window host;
        readonly RadioButton black, white;
        readonly FrameworkElement headphoneFallback,earFallback;
        readonly bool[] isWhite={true,true};
        bool phones,updating;
        int Slot {get{return phones?0:1;}}
#if !TEST
        readonly string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NothingAudio","finishes.txt");
#endif
        public ProductArt(Window window){
            host=window;
            black=(RadioButton)window.FindName("BlackFinish");
            white=(RadioButton)window.FindName("WhiteFinish");
            headphoneFallback=(FrameworkElement)window.FindName("HeadsetFallback");
            earFallback=(FrameworkElement)window.FindName("Buds");
#if !TEST
            try{
                if(File.Exists(file)){
                    string saved=File.ReadAllText(file);
                    if(saved.Length==2)for(int i=0;i<2;i++)isWhite[i]=saved[i]!='0';
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
#endif
            white.Checked+=delegate{Change(true);};
            black.Checked+=delegate{Change(false);};
        }
        public void Select(bool headphones){
            phones=headphones;
            updating=true;
            (isWhite[Slot]?white:black).IsChecked=true;
            updating=false;
            Display();
        }
        void Change(bool light){
            if(updating)return;
            isWhite[Slot]=light;
            Display();
#if !TEST
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file,(isWhite[0]?"1":"0")+(isWhite[1]?"1":"0"));
            }catch(IOException){}catch(UnauthorizedAccessException){}
#endif
        }
        void Display(){
            string finish=isWhite[Slot]?"Light":"Dark";
            host.Resources["Metal"]=host.Resources[finish+"Metal"];
            host.Resources["Rim"]=host.Resources[finish+"Rim"];
            headphoneFallback.Visibility=phones?Visibility.Visible:Visibility.Collapsed;
            earFallback.Visibility=phones?Visibility.Collapsed:Visibility.Visible;
            var view=phones?headphoneFallback:earFallback;
            view.Tag=(phones?"Headphone":"Ear")+(isWhite[Slot]?"White":"Black");
            AutomationProperties.SetName(view,(isWhite[Slot]?"White":"Black")+(phones?" Nothing Headphone (1)":" Nothing Ear"));
        }
    }
}
