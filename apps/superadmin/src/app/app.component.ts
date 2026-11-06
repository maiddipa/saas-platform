import { Component, inject, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ApiService, errorText } from './api';

interface Company { id:string; name:string; slug:string; type:'Shop'|'Booking'; domain?:string; isActive:boolean; createdAtUtc:string; }
interface Stats { companies:number; active:number; shops:number; bookings:number; }
@Component({
  selector: 'app-root', standalone: true, imports: [CommonModule, FormsModule],
  templateUrl: './app.component.html'
})
export class AppComponent implements OnInit {
  private api = inject(ApiService);
  loggedIn = this.api.isLoggedIn();
  email = ''; password = '';
  busy = false; error = ''; notice = '';
  companies: Company[] = [];
  stats: Stats = {companies:0,active:0,shops:0,bookings:0};
  company = {name:'',slug:'',type:'Shop' as 'Shop'|'Booking',domain:'',timeZoneId:'Europe/Sarajevo'};
  selectedCompanyId = ''; adminEmail = ''; adminPassword = '';

  ngOnInit(): void { if (this.loggedIn) this.refresh(); }
  clearMessages(): void { this.error = ''; this.notice = ''; }
  login(): void {
    this.clearMessages(); this.busy = true;
    this.api.login(this.email, this.password).subscribe({next: r => {
      this.busy = false;
      if (r.role !== 'SuperAdmin') { this.error = 'Ova prijava nije Super Admin.'; return; }
      this.api.setToken(r.token); this.loggedIn = true; this.password = ''; this.refresh();
    }, error: e => {this.busy = false; this.error = errorText(e);} });
  }
  logout(): void { this.api.clearToken(); this.loggedIn = false; this.companies = []; this.clearMessages(); }
  refresh(): void {
    this.api.get<Company[]>('/api/superadmin/companies').subscribe({next: v => this.companies = v,
      error: e => {this.error = errorText(e); if (e.status === 401 || e.status === 403) this.logout();}});
    this.api.get<Stats>('/api/superadmin/overview').subscribe({next: v => this.stats = v, error: e => this.error = errorText(e)});
  }
  createCompany(): void {
    this.clearMessages(); this.busy = true;
    this.api.post<Company>('/api/superadmin/companies', this.company).subscribe({next: (co) => {
      this.busy = false; this.notice = `Firma ${co.name} je kreirana.`;
      this.company = {name:'',slug:'',type:'Shop',domain:'',timeZoneId:'Europe/Sarajevo'};
      this.selectedCompanyId = co.id; this.refresh();
    },error:e=>{this.busy=false;this.error=errorText(e);}});
  }
  toggle(co: Company): void {
    this.clearMessages();
    this.api.patch(`/api/superadmin/companies/${co.id}/status`, {isActive: !co.isActive})
      .subscribe({next:()=>{this.notice='Status firme je promijenjen.';this.refresh();},error:e=>this.error=errorText(e)});
  }
  createAdmin(): void {
    if (!this.selectedCompanyId) return;
    this.clearMessages(); this.busy = true;
    this.api.post(`/api/superadmin/companies/${this.selectedCompanyId}/admins`,{email:this.adminEmail,password:this.adminPassword})
      .subscribe({next:()=>{this.busy=false;this.notice='Administrator je kreiran.';this.adminEmail='';this.adminPassword='';},error:e=>{this.busy=false;this.error=errorText(e);}});
  }
}
