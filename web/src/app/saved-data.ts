import {Component,OnInit,OnDestroy,signal} from '@angular/core';
import {api,ist} from './api';

interface Availability {status:string;last:string|null}

@Component({
  selector:'erp-saved-data',
  styles:[`
    aside{color:#734309;background:#fff6e5;border:1px solid #edcd92;border-radius:12px;
      padding:12px 16px;margin:0 0 16px;line-height:1.5}
    strong{display:block}small{display:block;margin-top:4px}
  `],
  template:`
    @if(data();as d){
      @if(d.status!=='Online' || !d.last){
        <aside role="status">
          <strong>{{d.last?'Using saved data':'Using ERP records'}} &middot; Tally {{d.status}}</strong>
          @if(d.last){Last successful stock sync {{ist(d.last)}} IST.}
          @else {No stock sync time available.}
          You can continue working. Verify prices and availability before confirming delivery.
          <small>New Tally changes will appear after the next successful sync.</small>
        </aside>
      }
    }
  `
})
export class SavedData implements OnInit,OnDestroy {
  data=signal<Availability|null>(null);
  ist=ist;
  timer?:number;
  ngOnInit(){
    this.refresh();
    this.timer=window.setInterval(()=>{if(!document.hidden)this.refresh();},60000);
  }
  ngOnDestroy(){window.clearInterval(this.timer);}
  async refresh(){
    try{this.data.set(await api<Availability>('/api/tally/availability'));}
    catch{this.data.set({status:'status unavailable',last:this.data()?.last??null});}
  }
}
