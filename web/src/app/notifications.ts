import { Component, OnInit, signal } from '@angular/core';
import { api, ist } from './api';

interface Times { morning:string; midday:string; evening:string }
interface Person extends Times {
  id:string; name:string; role:string; channel:string; email:string; phone:string;
  enabled:boolean; critical:boolean; frequency:string;
}
interface Schedule extends Times {
  enabled:boolean; zone:string; days:number[]; holidays:string[]; recipients:Person[];
}
interface Settings {
  schedule:Schedule; version:string; expires:string|null;
  history:{id:number;stamp:string;name:string;channel:string;slot:string;providerId:string|null}[];
}

@Component({
  selector:'erp-notifications',
  styles:[`
    .grid{display:grid;gap:14px;grid-template-columns:repeat(auto-fit,minmax(min(215px,100%),1fr))}
    .bar,.days,.toggle{display:flex;gap:10px;align-items:center;flex-wrap:wrap}
    .bar{justify-content:space-between}
    .toggle input,.days input{width:auto;min-height:auto;accent-color:#00736b}
    .days label{display:flex;gap:5px;align-items:center;background:#f3f7fa;padding:9px;border-radius:8px}
    fieldset{border:0;padding:0;min-width:0}
    article{border:1px solid #d6e4e7;padding:16px;margin:16px 0;border-radius:12px}
    .preview{background:#e7f6f2;color:#16453d;border-radius:10px;padding:14px;overflow-wrap:anywhere}
    .days,.grid,details,.toggle{margin:12px 0}
    summary{cursor:pointer;font-weight:600;color:#076662}
    small{display:block;line-height:1.5}
    code{overflow-wrap:anywhere}
    .status{font-weight:600;color:#85520b}
  `],
  template:`
  <section class="panel" id="notifications">
    <h2>Notification settings</h2>
    <p>Schedule company updates for approved recipients. Preview uses saved ERP data and sends nothing.</p>
    @if(model();as m){
      @if(m.schedule;as s){
        <fieldset [disabled]="busy()" (input)="clear()">
          <div class="bar">
            <label class="toggle"><input #active type="checkbox" [checked]="s.enabled" (change)="s.enabled=active.checked">
              Enable scheduled delivery</label>
            <button class="secondary" (click)="restore(s)">Restore company defaults</button>
          </div>
          <small>Default times are 8 AM and 8 PM IST. Set a midday time to add a third update. Clear any time to skip that update.</small>
          <div class="grid">
            <label>Time zone<input #zone list="zones" [value]="s.zone" (input)="s.zone=zone.value.trim()"></label>
            <datalist id="zones">@for(z of zones;track z){<option [value]="z"></option>}</datalist>
            @for(k of slots;track k){
              <label>{{labels[k]}}<input type="time" #clock [value]="s[k]" (input)="s[k]=clock.value"></label>
            }
          </div>
          <strong>Working days</strong>
          <div class="days">
            @for(day of days;track day;let i=$index){
              <label><input type="checkbox" [checked]="s.days.includes(i)" (change)="toggle(s,i)">{{day}}</label>
            }
          </div>
          <div class="bar">
            <label>Skip a holiday<input #holiday type="date"></label>
            <button class="secondary" (click)="addHoliday(s,holiday)">Add holiday</button>
          </div>
          @for(h of s.holidays;track h;let i=$index){
            <button class="secondary" (click)="s.holidays.splice(i,1)">Remove {{h}}</button>
          }
          <h3>Recipients · {{s.recipients.length}}</h3>
          <small>MD receives all sections. Managers see sales activity and stock. Sales sees enquiries and quotes, Accounts sees finance, and Warehouse sees stock.</small>
          @for(p of s.recipients;track p.id;let i=$index){
            <article>
              <div class="bar"><strong>{{p.name || 'New recipient'}}</strong>
                <button class="secondary" (click)="s.recipients.splice(i,1)">Remove</button></div>
              <div class="grid">
                <label>Name<input #name maxlength="80" [value]="p.name" (input)="p.name=name.value"></label>
                <label>Access<select #role (change)="p.role=role.value;p.critical=false;clear()">
                  @for(r of roles;track r){<option [selected]="p.role===r">{{r}}</option>}
                </select></label>
                <label>Channel<select #channel (change)="p.channel=channel.value">
                  @for(c of channels;track c){<option [selected]="p.channel===c">{{c}}</option>}
                </select></label>
                @if(p.channel!=='Email'){
                  <label>WhatsApp with country code<input #phone type="tel" placeholder="+91…" [value]="p.phone" (input)="p.phone=phone.value.trim()"></label>
                }
                @if(p.channel!=='WhatsApp'){
                  <label>Email<input #email type="email" [value]="p.email" (input)="p.email=email.value.trim()"></label>
                }
              </div>
              <details>
                <summary>Personal schedule · {{p.frequency}}</summary>
                <small>Blank times follow company settings. Weekly and monthly updates run on the first working day of the week or month and show that day's position.</small>
                <div class="grid">
                  <label>Frequency<select #freq (change)="p.frequency=freq.value">
                    @for(f of frequencies;track f){<option [selected]="p.frequency===f">{{f}}</option>}
                  </select></label>
                  @for(k of slots;track k){
                    <div><label>{{labels[k]}} · {{s[k] || 'Off'}}<input #time type="time" [disabled]="p[k]==='Off'" [value]="p[k]==='Off'?'':p[k]" (input)="p[k]=time.value"></label>
                      <label class="toggle"><input #skip type="checkbox" [checked]="p[k]==='Off'" (change)="p[k]=skip.checked?'Off':''">Skip</label>
                    </div>
                  }
                </div>
                @if(['MD','Manager','Warehouse'].includes(p.role)){
                  <label class="toggle"><input #critical type="checkbox" [checked]="p.critical" (change)="p.critical=critical.checked">Negative stock alert at next check, once per day including holidays</label>
                }
              </details>
              <label class="toggle"><input #approved type="checkbox" [checked]="p.enabled" (change)="p.enabled=approved.checked">I authorize updates to this recipient</label>
              @if(previews()[p.role];as text){<p class="preview">{{text}}</p>}
            </article>
          }
          <div class="bar">
            <button class="secondary" [disabled]="s.recipients.length>=30" (click)="add(s)">+ Add recipient</button>
            <button class="secondary" [disabled]="!s.recipients.length" (click)="preview(m)">Preview summaries</button>
            <button (click)="save(m)">Save notifications</button>
          </div>
          <p>Delivery requires an active n8n workflow and connected provider accounts. Save notifications separately from company details above.</p>
          <details>
            <summary>Connect n8n · {{m.expires?'Key expiry '+ist(m.expires)+' IST':'No key issued'}}</summary>
            <p>Use a separate X-Brief-Key header credential for this company. Replacing it immediately invalidates the previous key.</p>
            <button class="secondary" (click)="issue(m)">{{m.expires?'Replace key':'Issue 30-day key'}}</button>
            @if(key()){<p>Copy now and store privately.</p><code>{{key()}}</code><button (click)="key.set('')">Hide</button>}
          </details>
          <details>
            <summary>Recent delivery attempts · {{m.history.length}}</summary>
            @for(h of m.history;track h.id){
              <p>{{ist(h.stamp)}} IST · {{h.name}} · {{h.channel}} · {{h.slot}} · {{h.providerId?'Provider accepted':'Unconfirmed — check provider before retrying'}}</p>
            } @empty {<p>No delivery attempts yet.</p>}
          </details>
        </fieldset>
      }
    }
    <p class="status" role="status">{{message()}}</p>
  </section>`
})
export class Notifications implements OnInit {
  ist=ist;
  model=signal<Settings|null>(null);
  busy=signal(false);
  message=signal('');
  key=signal('');
  previews=signal<Record<string,string>>({});
  days=['Sun','Mon','Tue','Wed','Thu','Fri','Sat'];
  zones=['Asia/Kolkata','Asia/Singapore','Asia/Dubai','Europe/London','America/New_York','UTC'];
  roles=['MD','Manager','Sales','Accounts','Warehouse'];
  channels=['WhatsApp','Email','Both'];
  frequencies=['Daily','Weekly','Monthly'];
  slots=['morning','midday','evening'] as const;
  labels={morning:'Morning priorities',midday:'Midday (optional)',evening:'Evening summary'};
  root='/api/briefs';
  clear(){this.previews.set({});this.message.set('');}
  async run(action:()=>Promise<void>){
    if(this.busy())return;
    this.busy.set(true);this.message.set('');
    try{await action();}catch(e){this.message.set((e as Error).message);}
    finally{this.busy.set(false);}
  }
  async load(){this.model.set(await api<Settings>(this.root));}
  ngOnInit(){this.run(()=>this.load());}
  restore(s:Schedule){
    Object.assign(s,{zone:'Asia/Kolkata',days:[1,2,3,4,5,6,0],morning:'08:00',midday:'',evening:'20:00'});
    this.clear();
  }
  toggle(s:Schedule,i:number){s.days=s.days.includes(i)?s.days.filter(d=>d!==i):[...s.days,i];}
  addHoliday(s:Schedule,h:HTMLInputElement){
    if(h.value && !s.holidays.includes(h.value))s.holidays.push(h.value);
    h.value='';
  }
  add(s:Schedule){
    s.recipients.push({id:crypto.randomUUID(),name:'',role:'Sales',channel:'WhatsApp',phone:'',email:'',
      enabled:false,critical:false,frequency:'Daily',morning:'',midday:'',evening:''});
    this.clear();
  }
  payload(m:Settings){return {version:m.version,schedule:m.schedule};}
  preview(m:Settings){this.run(async()=>{
    this.previews.set(await api<Record<string,string>>(this.root+'/preview','POST',this.payload(m)));
    this.message.set('Preview ready above. Nothing sent.');
  });}
  save(m:Settings){this.run(async()=>{
    await api(this.root,'PUT',this.payload(m));
    await this.load();this.message.set('Notification settings saved.');
  });}
  issue(m:Settings){
    if(m.expires && !confirm('Replace the current key? Update n8n immediately afterwards.'))return;
    this.run(async()=>{
      this.key.set((await api<{key:string}>(this.root+'/key','POST')).key);
      m.expires=new Date(Date.now()+30*86400000).toISOString();
    });
  }
}
