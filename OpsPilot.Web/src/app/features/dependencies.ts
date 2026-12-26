import { Component, computed, effect, viewChild, ElementRef } from '@angular/core';

import { of } from 'rxjs';

import { UI } from '../shared/ui';
import { Impact } from '../shared/operations';

import { query } from '../core/api';
import * as M from '../core/models';
import { Base } from '../shared/base';
import cytoscape from 'cytoscape';
@Component({
  imports: [...UI, Impact],
  template: `
    <op-header title="Dependencies" sub="A → B means A depends on B">
      <button (click)="cy?.fit(undefined, 50)">Fit graph</button>
    </op-header>
    <div class="filters">
      <input placeholder="Search services" [(ngModel)]="search" />
      <select aria-label="Inspect service" [(ngModel)]="service">
        <option value="">Inspect service</option>
        @for (s of ws.list(); track s.id) {
          @if (s.name.toLowerCase().includes(search().toLowerCase())) {
            <option [value]="s.id">{{ s.name }}</option>
          }
        }
      </select>
    </div>
    <op-state [state]="graph.state()" [empty]="!graph.data()?.nodes?.length" />
    <div class="split wide">
      <section class="panel">
        <div #canvas style="height:460px"></div>
        <div class="pad row wrap">
          <span class="green">● Operational</span>
          <span class="amber">● Degraded</span>
          <span class="red">● Down</span>
          Violet · upstream / Amber · downstream
        </div>
      </section>
      <op-panel title="Potential impact">
        @if (service()) {
          <a class="pad" [routerLink]="['/services', service()]">{{ ws.name(service()) }} ↗</a>
        }
        <op-state [state]="radius.state()" />
        @if (radius.data(); as r) {
          <op-impact [radius]="r" />
        } @else {
          <p class="pad">Choose a service to explore its blast radius.</p>
        }
      </op-panel>
    </div>
  `,
})
export class Dependencies extends Base {
  graph = query(() => this.api.get<M.Graph>('dependencies/graph'));
  radius = query(() =>
    this.service()
      ? this.api.get<M.Radius>('dependencies/services/' + this.service() + '/blast-radius')
      : of(null),
  );
  private changes = this.ws.live.watch(['ServiceHealthChanged', 'ServiceChanged'], () => {
    this.graph.refresh();
    this.radius.refresh();
  });
  // Query order and health can change independently of topology.
  private topology = computed(() => this.graph.data(), {
    equal: (a, b) => {
      if (!a || !b || a.nodes.length !== b.nodes.length || a.edges.length !== b.edges.length) return false;
      const nodes = new Set(a.nodes.map((n) => n.id));
      const edges = new Map(a.edges.map((e) => [e.id, e]));
      return (
        b.nodes.every((n) => nodes.has(n.id)) &&
        b.edges.every((e) => {
          const previous = edges.get(e.id);
          return previous?.serviceId === e.serviceId && previous.dependsOnServiceId === e.dependsOnServiceId;
        })
      );
    },
  });
  canvas = viewChild.required<ElementRef>('canvas');
  cy?: cytoscape.Core;
  constructor() {
    super();
    effect((onCleanup) => {
      const g = this.topology();
      if (!g?.nodes.length) return;
      const cy = (this.cy = cytoscape({
        container: this.canvas().nativeElement,
        elements: [
          ...g.nodes.map((s) => ({
            data: {
              id: s.id,
              label: s.name,
              color:
                ({ Down: '#ed6576', Operational: '#35bc93', Degraded: '#eca348' } as Record<string, string>)[
                  s.observedStatus
                ] || '#84899a',
            },
          })),
          ...g.edges.map((e) => ({ data: { id: e.id, source: e.serviceId, target: e.dependsOnServiceId } })),
        ],
        layout: { name: g.nodes.length > 120 ? 'grid' : 'breadthfirst' },
        style: [
          {
            selector: 'node',
            style: {
              label: 'data(label)',
              'background-color': 'data(color)',
              color: '#999aae',
              'font-size': 12,
              'text-margin-y': -7,
            },
          },
          {
            selector: 'edge',
            style: {
              'curve-style': 'bezier',
              'target-arrow-shape': 'triangle',
              'line-color': '#696f89',
              'target-arrow-color': '#696f89',
              width: 2,
            },
          },
          { selector: '.up', style: { 'line-color': '#9775ff', 'target-arrow-color': '#9775ff' } },
          { selector: '.down', style: { 'line-color': '#e7a544', 'target-arrow-color': '#e7a544' } },
          { selector: '.selected', style: { 'border-width': 5, 'border-color': '#9775ff' } },
        ],
      }));
      cy.on('tap', 'node', (e) => this.service.set(e.target.id()));
      const observer = new ResizeObserver(() => cy.resize());
      observer.observe(this.canvas().nativeElement);
      onCleanup(() => {
        observer.disconnect();
        cy.destroy();
      });
    });
    effect(() => {
      const graph = this.graph.data(),
        cy = this.cy;
      if (!graph || !cy || cy.destroyed()) return;
      cy.batch(() => {
        for (const node of graph.nodes)
          cy.getElementById(node.id).data({
            label: node.name,
            color:
              ({ Down: '#ed6576', Operational: '#35bc93', Degraded: '#eca348' } as Record<string, string>)[
                node.observedStatus
              ] || '#84899a',
          });
      });
    });
    effect(() => {
      this.topology();
      const id = this.service(),
        cy = this.cy;
      if (!cy || cy.destroyed()) return;
      cy.elements().removeClass('up down selected');
      if (id) {
        const n = cy.getElementById(id);
        n.addClass('selected');
        n.successors().addClass('up');
        n.predecessors().addClass('down');
        cy.fit(n.closedNeighborhood(), 48);
      }
    });
  }
}
